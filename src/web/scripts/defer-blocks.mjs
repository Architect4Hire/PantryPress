// Which of the site's components can never be fetched by a reader (RND-007, PP7.8).
//
// The public site is only ever entered by a document load: its links are plain `href`s and the browser never fetches
// page data (PP-D08, rendering.md), so every render in the browser is a hydration of what the server sent. A
// `@defer` block whose triggers are all `hydrate …` therefore has no trigger that can ever fire in the browser:
// `hydrate never` renders on the server and is never claimed, and its code is never asked for. The budget counts what a
// reader can download for a page, so those chunks are reported apart from it rather than counted in it.
//
// The reading below is deliberately literal, and errs towards counting: a component is treated as never fetched only
// when it is named inside such a block and nowhere else in any template. Anything named anywhere else - eagerly, or in a
// block with a trigger that can fire - is counted, as is any chunk whose exports this cannot account for.

/** The tokens a selector puts in a template: its element names and its attribute names. */
export function selectorTokens(selector) {
  const tokens = new Set();
  for (const part of selector.split(',')) {
    const element = /^\s*([a-z][\w-]*)/i.exec(part);
    if (element !== null) {
      tokens.add(element[1]);
    }
    for (const attribute of part.matchAll(/\[\s*([\w-]+)/g)) {
      tokens.add(attribute[1]);
    }
  }
  return [...tokens];
}

/** The template a component declares, as written, or null for a file that declares none. */
export function templateOf(source) {
  const at = source.indexOf('template: `');
  if (at === -1) {
    return null;
  }
  const from = at + 'template: `'.length;
  const to = source.indexOf('`', from);
  return to === -1 ? null : source.slice(from, to);
}

/** Every component or directive a file declares: its class, and the tokens its selector puts in a template. */
export function declarationsIn(source) {
  const found = [];
  for (const match of source.matchAll(/selector:\s*'([^']+)'/g)) {
    const after = /export class (\w+)/.exec(source.slice(match.index));
    if (after !== null) {
      found.push({ className: after[1], tokens: selectorTokens(match[1]) });
    }
  }
  return found;
}

/**
 * The spans of a template held by `@defer` blocks whose triggers are all `hydrate …`, and so can never be fetched.
 * A `@defer` written in a comment is not one: only a block followed by its own braces counts.
 */
export function hydrateOnlySpans(template) {
  const spans = [];
  for (const match of template.matchAll(/@defer\s*\(([^)]*)\)\s*\{/g)) {
    const line = template.lastIndexOf('\n', match.index) + 1;
    if (/^\s*\*/.test(template.slice(line, match.index))) {
      continue;
    }
    let depth = 1;
    let at = match.index + match[0].length;
    while (depth > 0 && at < template.length) {
      if (template[at] === '{') {
        depth += 1;
      } else if (template[at] === '}') {
        depth -= 1;
      }
      at += 1;
    }
    const triggers = match[1].split(';').map((trigger) => trigger.trim());
    if (triggers.every((trigger) => trigger.startsWith('hydrate'))) {
      spans.push([match.index + match[0].length, at - 1]);
    }
  }
  return spans;
}

/**
 * The classes no reader can fetch, from every source given as `{ path, source }`: those named only inside blocks that
 * can never be fetched. Also answers every class the sources declare, so a chunk exporting something these did not
 * declare is counted rather than guessed at.
 */
export function neverFetched(files) {
  const byToken = new Map();
  const declared = new Set();
  for (const { source } of files) {
    for (const { className, tokens } of declarationsIn(source)) {
      declared.add(className);
      for (const token of tokens) {
        byToken.set(token, className);
      }
    }
  }

  const never = new Set();
  const elsewhere = new Set();
  for (const { source } of files) {
    const template = templateOf(source);
    if (template === null) {
      continue;
    }
    const spans = hydrateOnlySpans(template);
    const inSpan = (at) => spans.some(([from, to]) => at >= from && at < to);
    for (const [token, className] of byToken) {
      for (const use of template.matchAll(new RegExp(`[<\\s[(]${token}[\\s\\]>=/]`, 'g'))) {
        (inSpan(use.index) ? never : elsewhere).add(className);
      }
    }
  }

  for (const className of elsewhere) {
    never.delete(className);
  }
  return { never, declared };
}
