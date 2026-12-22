// The font files a public page can load, for the four-font rule (rendering.md, CUS-STD-06, PP7.4): every address an
// `@font-face` rule's `src` names, in the page's inline styles and in each style sheet it loads, and every font the
// document preloads or prefetches. Pure: the budget check (`check-site-budget.mjs`) hands it the texts - every sheet the
// page reaches, through `@import` too - resolves the addresses to files in the build, and refuses a face declared
// anywhere else (a component's styles in a script chunk), so nothing it is handed hides a font.
//
// It counts every address, fallbacks included, so a face with a fallback counts twice: the registry ships WOFF2 alone
// (PP11.3), one address per face. A face split by `unicode-range` is counted once per file, as the rule counts files a
// page can load, not the ones a given page's words happen to need. A `data:` font is a file too, carried inside its
// style sheet.

/**
 * @param {{ html: string, sheets: { from: string, text: string }[] }} page The document, and each style sheet it loads
 *   (its inline styles included) with where its relative addresses resolve from.
 * @returns {{ from: string, url: string }[]} Each font address, with where it was named, in the order met.
 */
export function fontAddresses({ html, sheets }) {
  const found = [];
  for (const sheet of sheets) {
    const text = sheet.text.replace(/\/\*[\s\S]*?\*\//g, '');
    for (const face of text.matchAll(/@font-face\s*\{(?<body>[^}]*)\}/gi)) {
      const body = face.groups.body;
      for (const src of body.matchAll(/(?:^|;)\s*src\s*:/gi)) {
        const value = declarationValue(body, src.index + src[0].length);
        for (const url of value.matchAll(
          /url\(\s*(?:"(?<a>[^"]*)"|'(?<b>[^']*)'|(?<c>[^)\s]*))\s*\)/gi,
        )) {
          found.push({ from: sheet.from, url: url.groups.a ?? url.groups.b ?? url.groups.c });
        }
      }
    }
  }
  for (const link of html.matchAll(/<link\b(?<attributes>[^>]*)>/gi)) {
    const { attributes } = link.groups;
    const rel = (attribute(attributes, 'rel') ?? '').toLowerCase().split(/\s+/);
    const as = attribute(attributes, 'as')?.toLowerCase();
    const href = attribute(attributes, 'href');
    if (
      (rel.includes('preload') || rel.includes('prefetch')) &&
      as === 'font' &&
      href !== undefined
    ) {
      found.push({ from: 'document', url: href });
    }
  }
  return found;
}

/** An address on another origin, which no font may come from (design-system.md: no remote fonts). */
export function isRemote(url) {
  return /^[a-z][a-z0-9+.-]*:|^\/\//i.test(url) && !/^data:/i.test(url);
}

// A declaration's value from `start` to the `;` that ends it: one inside parentheses or quotes, such as a `data:`
// address's `;base64`, does not.
function declarationValue(text, start) {
  let depth = 0;
  let quote = '';
  for (let i = start; i < text.length; i++) {
    const c = text[i];
    if (quote) {
      if (c === quote) quote = '';
    } else if (c === '"' || c === "'") {
      quote = c;
    } else if (c === '(') {
      depth++;
    } else if (c === ')') {
      depth = Math.max(0, depth - 1);
    } else if (c === ';' && depth === 0) {
      return text.slice(start, i);
    }
  }
  return text.slice(start);
}

function attribute(attributes, name) {
  const match = new RegExp(
    `(?:^|\\s)${name}\\s*=\\s*(?:"(?<a>[^"]*)"|'(?<b>[^']*)'|(?<c>[^\\s"'>]+))`,
    'i',
  ).exec(attributes);
  return match ? (match.groups.a ?? match.groups.b ?? match.groups.c) : undefined;
}
