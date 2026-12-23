import assert from 'node:assert/strict';
import { test } from 'node:test';
import {
  declarationsIn,
  hydrateOnlySpans,
  neverFetched,
  selectorTokens,
  templateOf,
} from './defer-blocks.mjs';

/*
 * Which of the site's components no reader can fetch (RND-007, PP7.8). The reading must err towards counting: a chunk
 * wrongly called unfetchable is a page charged too little, which is the one mistake the budget may not make.
 */

const component = (selector, className, template) =>
  `@Component({\n  selector: '${selector}',\n  template: \`\n${template}\n\`,\n})\nexport class ${className} {}\n`;

test('reads a bare element by its name, and an element with an attribute by the attribute', () => {
  assert.deepEqual(selectorTokens('pps-site-header'), ['pps-site-header']);
  assert.deepEqual(selectorTokens('[ppsBodyHtml]'), ['ppsBodyHtml']);
  assert.deepEqual(selectorTokens('button[pprButton], a[pprButton]'), ['pprButton']);
  // A plain `<input>` is not the input directive, and `type` is not what the directive is recognised by: reading
  // either as one would call a fetchable chunk unfetchable, the one mistake the budget may not make. Found at PP7.9,
  // where a print page writes its own `<input type="checkbox">` inside a block that never hydrates.
  assert.deepEqual(
    selectorTokens('input[pprInput]:not([type=checkbox]):not([type=radio]), textarea[pprInput]'),
    ['pprInput'],
  );
});

test('reads a file’s template, and answers nothing for a file with none', () => {
  assert.equal(templateOf('const x = 1;'), null);
  assert.equal(templateOf('template: `<p>hi</p>`,'), '<p>hi</p>');
});

test('reads every component a file declares, with its class', () => {
  const source = component('a-one', 'One', '<p></p>') + component('a-two', 'Two', '<p></p>');
  assert.deepEqual(
    declarationsIn(source).map((d) => d.className),
    ['One', 'Two'],
  );
});

test('finds a block whose triggers are all hydrate, and no other', () => {
  const spans = (template) => hydrateOnlySpans(template).length;
  assert.equal(spans('@defer (hydrate never) { <a-one /> }'), 1);
  assert.equal(spans('@defer (hydrate on interaction) { <a-one /> }'), 1);
  // A trigger that can fire in the browser makes the block fetchable, whatever its hydrate trigger says.
  assert.equal(spans('@defer (on idle; hydrate on interaction) { <a-one /> }'), 0);
  assert.equal(spans('@defer (on viewport) { <a-one /> }'), 0);
  assert.equal(spans('@defer (when ready(); hydrate never) { <a-one /> }'), 0);
  // A `@defer` written in a comment is not a block.
  assert.equal(spans(' * inside `@defer (hydrate never)` { nothing }'), 0);
});

test('keeps the braces of a block that holds blocks of its own', () => {
  const template = '@defer (hydrate never) { @if (x) { <a-one /> } } <a-two />';
  const [[from, to]] = hydrateOnlySpans(template);
  const held = template.slice(from, to);
  assert.ok(held.includes('<a-one />'));
  assert.ok(!held.includes('<a-two />'));
});

test('calls a component unfetchable only when it is named in such a block and nowhere else', () => {
  const files = [
    {
      path: 'host.ts',
      source: component('a-host', 'Host', '@defer (hydrate never) { <a-one /> }'),
    },
    { path: 'one.ts', source: component('a-one', 'One', '<p></p>') },
  ];
  const { never, declared } = neverFetched(files);
  assert.deepEqual([...never], ['One']);
  assert.deepEqual([...declared].sort(), ['Host', 'One']);
});

test('counts a component named anywhere a reader could reach, however often it is named elsewhere', () => {
  const host = component(
    'a-host',
    'Host',
    '@defer (hydrate never) { <a-one /> }\n@defer (on idle; hydrate on interaction) { <a-one /> }',
  );
  const { never } = neverFetched([
    { path: 'host.ts', source: host },
    { path: 'one.ts', source: component('a-one', 'One', '<p></p>') },
  ]);
  assert.deepEqual([...never], []);
});

test('counts a component a fetchable component names, though only a never block names that one', () => {
  // `Two` is named by `One`'s own template, outside any block, so waking `One` fetches it.
  const files = [
    {
      path: 'host.ts',
      source: component('a-host', 'Host', '@defer (hydrate never) { <a-one /> }'),
    },
    { path: 'one.ts', source: component('a-one', 'One', '<a-two />') },
    { path: 'two.ts', source: component('a-two', 'Two', '<p></p>') },
  ];
  assert.deepEqual([...neverFetched(files).never].sort(), ['One']);
});

test('names the site’s own four, and no more', async () => {
  const { readdirSync, readFileSync } = await import('node:fs');
  const { join } = await import('node:path');
  const walk = (dir) =>
    readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
      const path = join(dir, entry.name);
      if (entry.isDirectory()) {
        return walk(path);
      }
      return path.endsWith('.ts') && !path.endsWith('.spec.ts')
        ? [{ path, source: readFileSync(path, 'utf8') }]
        : [];
    });
  const files = [
    ...walk('projects/pantrypress-site/src/app'),
    ...walk('projects/pantrypress-ui/themes/src'),
  ];
  // The frame's header and footer, the top of a post, and every part of its body: each renders on the server inside a
  // `hydrate never` block and is never claimed. `e2e-site` proves the same four are never requested by a browser.
  assert.deepEqual([...neverFetched(files).never].sort(), [
    'BodyHtml',
    'PostHead',
    'SiteFooter',
    'SiteHeader',
  ]);
});
