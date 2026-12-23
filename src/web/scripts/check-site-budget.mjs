// The public site's RND-007 budget and ARCH-005 determinism, checked against the production build (PP7.2). Run after
// `npm run build:site`: `npm run budget`.
//
// For each page it renders, it counts every first-party script and stylesheet the page can ever load, as it is sent:
// the document's own inline scripts and styles, the scripts and stylesheets it names (module preloads, preloads, and
// prefetches included), everything those import, and every chunk they can load on demand - the islands' code, as if
// the reader woke every one. A chunk no reader can ever fetch is reported apart from the budget rather than counted in
// it (`defer-blocks.mjs`): a `@defer` block whose triggers are all `hydrate …` renders on the server and is never
// claimed, so its code is never asked for, and counting it would charge a page for bytes nobody downloads. The reading
// errs towards counting, so the figure stays an upper bound.
// Each file is compressed on its own, as the edge sends it, except a file under 1 KB, which
// Front Door sends as it is and is counted raw. It fails when a page is over its budget with gzip (the larger of the
// two; brotli is reported beside it), and when a page names a script or stylesheet by an absolute address: no
// third-party script is allowed before PP-D11's allow-list (PP15), and a first-party file named that way would otherwise
// fall out of the count. The limit is `BUDGET_BYTES`, below.
//
// It also fails when a page renders differently twice - the very first render after the server starts against the
// next - or differently for a query string, which page data never holds (ARCH-005).
//
// Reported beside the budget, not counted in it: the code of every block that can never be fetched (above), the page
// data the document carries for hydration (`ng-state`, JSON, which RND-007 does not count as script), and the CSP hash
// of every inline script and style, which the per-site policy must allow (PP9.6).
//
// Fonts are not bytes of the budget; they have a rule of their own (rendering.md, CUS-STD-06, PP7.4): a page fails when
// it can load more than four font files - every address an `@font-face` rule names in its inline styles and the style
// sheets it loads, and every font it preloads (`font-files.mjs`) - or a font from another origin.
//
// What it cannot yet tell apart: a chunk a page can load from one only another route loads. With one route that is
// exact; once routes are lazy (PP8), every route's chunk is reachable from `main`, so the count becomes the whole
// application's - an upper bound, never an undercount - until it attributes chunks per route.
import { createHash } from 'node:crypto';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, join, normalize, relative } from 'node:path';
import { brotliCompressSync, constants, gzipSync } from 'node:zlib';
import { neverFetched } from './defer-blocks.mjs';
import { fontAddresses, isRemote } from './font-files.mjs';
import { browserDir, startSite } from './site-server.mjs';

/*
 * RND-007's budget, raised from 100,000 at PP7.9 (owner, 2026-12-23) with the reason measured and recorded in the
 * decision log. The 100,000 was set before the recipe card (PP7.7), its controls (PP7.8) and the print page existed; the
 * Angular runtime and the client router are about 84,000 of what a page now loads, and the site's own code about 17,000.
 * The print page could not be added under the old figure by any arrangement of its code: the post page measured 100,306
 * with the print route removed altogether.
 */
const BUDGET_BYTES = 110_000;
// The site's own components and the reader primitives it shows, for telling a chunk no reader can fetch from an island's.
const SOURCES = ['projects/pantrypress-site/src/app', 'projects/pantrypress-ui/themes/src'];
const MAX_FONT_FILES = 4;
const EDGE_COMPRESSES_FROM_BYTES = 1024;
// Every page the site builds: RND-007 is per page, and a recipe's print page is one (PP7.9).
const PAGES = ['/', '/lemon-tart/print'];
const QUERY = '?utm_source=check&page=other';

const sources = SOURCES.flatMap((dir) => typescriptIn(dir));
const { never: neverFetchedClasses, declared: declaredClasses } = neverFetched(sources);

const site = await startSite();
const problems = [];
try {
  for (const page of PAGES) {
    const first = await render(site.origin, page);
    const second = await render(site.origin, page);
    const queried = await render(site.origin, `${page}${QUERY}`);
    if (first !== second) {
      problems.push(`${page} rendered two different documents from the same page data (ARCH-005).`);
    }
    if (first !== queried) {
      problems.push(`${page} rendered differently for a query string (ARCH-005).`);
    }
    report(page, first);
  }
} finally {
  await site.stop();
}

if (problems.length > 0) {
  console.error(
    ['The public site is over its budget or its fonts, or not deterministic:', ...problems].join(
      '\n  ',
    ),
  );
  process.exit(1);
}
console.log(
  `Site budget checked: ${PAGES.length} page(s), each within ${BUDGET_BYTES.toLocaleString('en-US')} bytes.`,
);

async function render(origin, page) {
  const response = await fetch(new URL(page, origin));
  if (response.status !== 200) {
    throw new Error(`${page} answered ${response.status}.`);
  }
  return await response.text();
}

function report(page, html) {
  const rows = [];
  const hashes = [];
  const inlineStyles = [];
  let state = 0;

  for (const script of html.matchAll(
    /<script\b(?<attributes>[^>]*)>(?<body>[\s\S]*?)<\/script>/gi,
  )) {
    const { attributes, body } = script.groups;
    if (attribute(attributes, 'src') !== undefined) {
      continue;
    }
    const type = attribute(attributes, 'type')?.toLowerCase();
    if (type === 'application/json' || type === 'application/ld+json') {
      if (attribute(attributes, 'id') === 'ng-state') {
        state += Buffer.byteLength(body);
      }
      continue;
    }
    const id = attribute(attributes, 'id');
    const name = `inline script${id ? ` #${id}` : ''}`;
    rows.push(measure(name, 'initial', Buffer.from(body), false));
    hashes.push(`${name}: 'sha256-${createHash('sha256').update(body).digest('base64')}'`);
  }
  for (const style of html.matchAll(/<style\b[^>]*>(?<body>[\s\S]*?)<\/style>/gi)) {
    const body = style.groups.body;
    inlineStyles.push(body);
    rows.push(measure('inline style', 'initial', Buffer.from(body), false));
    hashes.push(`inline style: 'sha256-${createHash('sha256').update(body).digest('base64')}'`);
  }

  const named = new Set();
  for (const tag of html.matchAll(/<(?<tag>script|link)\b(?<attributes>[^>]*)>/gi)) {
    const { attributes } = tag.groups;
    const isScript = tag.groups.tag.toLowerCase() === 'script';
    const url = isScript ? attribute(attributes, 'src') : attribute(attributes, 'href');
    if (url === undefined || (!isScript && !counted(attributes))) {
      continue;
    }
    if (/^[a-z][a-z0-9+.-]*:|^\/\//i.test(url)) {
      problems.push(
        `${page} names ${url} by an absolute address: no third-party script is allowed yet (PP-D11), and a first-party file named so is not counted.`,
      );
      continue;
    }
    named.add(fileOf(url, browserDir));
  }
  // An inline style's imports load with the document, as a named sheet does (PP7.4 review).
  for (const body of inlineStyles) {
    for (const path of cssImports(body)) {
      if (/^[a-z][a-z0-9+.-]*:|^\/\//i.test(path)) {
        problems.push(`${page} imports ${path} from elsewhere in an inline style.`);
        continue;
      }
      named.add(fileOf(path, browserDir));
    }
  }

  const initial = closure([...named], false);
  const onDemand = closure([...initial], true).filter((file) => !initial.includes(file));
  for (const file of initial) {
    rows.push(measure(relative(browserDir, file), 'initial', readFileSync(file), true));
  }
  for (const file of onDemand) {
    const when = fetchable(file) ? 'on demand' : 'never fetched';
    rows.push(measure(relative(browserDir, file), when, readFileSync(file), true));
  }

  const sum = (when, key) =>
    rows
      .filter((row) => when === undefined || row.when === when)
      .reduce((total, row) => total + row[key], 0);
  const inBudget = (row) => row.when !== 'never fetched';
  const total = (key) => rows.filter(inBudget).reduce((all, row) => all + row[key], 0);
  const gzip = total('gzip');
  const line = (name, raw, gz, br) =>
    console.log(`  ${name.padEnd(52)} ${bytes(raw)} ${bytes(gz)} ${bytes(br)}`);

  console.log(`\n${page}`);
  line(`${'file'.padEnd(42)} when`, 'raw', 'gzip', 'brotli');
  for (const row of rows) {
    line(`${row.name.padEnd(42)} ${row.when}`, row.raw, row.gzip, row.brotli);
  }
  line('initial', sum('initial', 'raw'), sum('initial', 'gzip'), sum('initial', 'brotli'));
  line('every island woken', total('raw'), gzip, total('brotli'));
  console.log(
    `  budget ${BUDGET_BYTES.toLocaleString('en-US')} bytes gzip: ${((gzip / BUDGET_BYTES) * 100).toFixed(1)}% used`,
  );
  if (rows.some((row) => row.when === 'never fetched')) {
    line(
      'never fetched, not counted',
      sum('never fetched', 'raw'),
      sum('never fetched', 'gzip'),
      sum('never fetched', 'brotli'),
    );
  }
  console.log(`  page data carried for hydration (ng-state, not counted): ${state} bytes raw`);
  for (const hash of hashes) {
    console.log(`  CSP ${hash}`);
  }

  const sheets = [
    ...inlineStyles.map((text) => ({ from: browserDir, text })),
    ...[...initial, ...onDemand]
      .filter((file) => file.endsWith('.css'))
      .map((file) => ({ from: dirname(file), text: readFileSync(file, 'utf8') })),
  ];
  const fonts = new Set();
  // A sheet's addresses resolve from its own folder, an inline style's and a preload's from the document's.
  for (const { from, url } of fontAddresses({ html, sheets })) {
    if (isRemote(url)) {
      problems.push(`${page} loads the font ${url} from another origin: fonts are self-hosted.`);
      continue;
    }
    fonts.add(/^data:/i.test(url) ? url : fileOf(url, from === 'document' ? browserDir : from));
  }
  // A face in a script (a component's styles, which Angular bundles into its chunk) would load a font the sheets above
  // never show, so fonts come from style sheets alone.
  for (const file of [...initial, ...onDemand].filter((f) => f.endsWith('.js'))) {
    if (/@font-face/i.test(readFileSync(file, 'utf8'))) {
      problems.push(
        `${relative(browserDir, file)} declares a font in script: fonts come only from a style sheet.`,
      );
    }
  }
  console.log(`  font files: ${fonts.size} of at most ${MAX_FONT_FILES}`);
  for (const font of fonts) {
    console.log(
      `    ${/^data:/i.test(font) ? `${font.slice(0, 40)}…` : relative(browserDir, font)}`,
    );
  }
  if (fonts.size > MAX_FONT_FILES) {
    problems.push(
      `${page} can load ${fonts.size} font files; rendering.md allows ${MAX_FONT_FILES}.`,
    );
  }

  if (gzip > BUDGET_BYTES) {
    problems.push(
      `${page} can load ${gzip} bytes of first-party script and style (gzip); RND-007 allows ${BUDGET_BYTES}.`,
    );
  }
}

// A link that loads script or style: a stylesheet, a module preload, or a preload or prefetch of a script or style.
function counted(attributes) {
  const rel = (attribute(attributes, 'rel') ?? '').toLowerCase().split(/\s+/);
  if (rel.includes('stylesheet') || rel.includes('modulepreload')) {
    return true;
  }
  if (rel.includes('preload') || rel.includes('prefetch')) {
    const as = attribute(attributes, 'as')?.toLowerCase();
    const href = attribute(attributes, 'href') ?? '';
    return as === 'script' || as === 'style' || /\.(?:m?js|css)(?:[?#]|$)/i.test(href);
  }
  return false;
}

/**
 * Whether a reader could ever fetch this chunk: yes unless every component it exports is one the site names only inside
 * a block that can never be fetched. A chunk whose exports these sources never declared - a shared dependency chunk,
 * whose names the build has rewritten - is counted, because nothing here can say it is not fetched.
 */
function fetchable(file) {
  const exported = [...readFileSync(file, 'utf8').matchAll(/\bas ([A-Z]\w+)\s*[,}]/g)].map(
    (match) => match[1],
  );
  const known = exported.filter((name) => declaredClasses.has(name));
  return known.length === 0 || known.some((name) => !neverFetchedClasses.has(name));
}

// The files a set of files reaches through static imports and CSS @import, and through dynamic imports when asked.
function closure(start, followDynamic) {
  const seen = new Set();
  const queue = [...start];
  while (queue.length > 0) {
    const file = queue.shift();
    if (seen.has(file)) {
      continue;
    }
    seen.add(file);
    const source = readFileSync(file, 'utf8');
    if (file.endsWith('.css')) {
      for (const path of cssImports(source)) {
        if (/^[a-z][a-z0-9+.-]*:|^\/\//i.test(path)) {
          problems.push(`${relative(browserDir, file)} imports ${path} from elsewhere.`);
          continue;
        }
        queue.push(fileOf(path, dirname(file)));
      }
      continue;
    }
    // esbuild writes static imports with quotes and the dynamic ones Angular's loaders make with backticks.
    for (const match of source.matchAll(
      /\b(?:from|import)\s*(?<dynamic>\(?)\s*["'`](?<path>\.{1,2}\/[^"'`]+\.js)["'`]/g,
    )) {
      if (match.groups.dynamic && !followDynamic) {
        continue;
      }
      queue.push(fileOf(match.groups.path, dirname(file)));
    }
  }
  return [...seen];
}

/** Every TypeScript source under a folder, less its tests, as `defer-blocks.mjs` reads them. */
function typescriptIn(dir) {
  const found = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const path = join(dir, entry.name);
    if (entry.isDirectory()) {
      found.push(...typescriptIn(path));
    } else if (path.endsWith('.ts') && !path.endsWith('.spec.ts')) {
      found.push({ path, source: readFileSync(path, 'utf8') });
    }
  }
  return found;
}

// The addresses a style sheet's `@import` rules name.
function cssImports(text) {
  return [...text.matchAll(/@import\s+(?:url\(\s*)?["']?(?<path>[^"')\s;]+)["']?/gi)].map(
    (match) => match.groups.path,
  );
}

function fileOf(url, base) {
  const path = decodeURIComponent(url.replace(/[?#].*$/, ''));
  const file = path.startsWith('/')
    ? normalize(join(browserDir, path))
    : normalize(join(base, path));
  if (!file.startsWith(browserDir) || !existsSync(file)) {
    throw new Error(`The page names ${url}, which is not in the build.`);
  }
  return file;
}

// What a file costs as sent: a file under the edge's threshold goes uncompressed. Inline blocks travel inside the
// compressed document, so they are always counted compressed.
function measure(name, when, buffer, isFile) {
  if (isFile && buffer.length < EDGE_COMPRESSES_FROM_BYTES) {
    return { name, when, raw: buffer.length, gzip: buffer.length, brotli: buffer.length };
  }
  return {
    name,
    when,
    raw: buffer.length,
    gzip: gzipSync(buffer).length,
    brotli: brotliCompressSync(buffer, { params: { [constants.BROTLI_PARAM_QUALITY]: 11 } }).length,
  };
}

function attribute(attributes, name) {
  const match = new RegExp(
    `(?:^|\\s)${name}\\s*=\\s*(?:"(?<a>[^"]*)"|'(?<b>[^']*)'|(?<c>[^\\s"'>]+))`,
    'i',
  ).exec(attributes);
  return match ? (match.groups.a ?? match.groups.b ?? match.groups.c) : undefined;
}

function bytes(value) {
  return String(value).padStart(8);
}
