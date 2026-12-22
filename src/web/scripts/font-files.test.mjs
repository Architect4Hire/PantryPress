// `npm run test:scripts`: the four-font rule's counting (PP7.4).
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { fontAddresses, isRemote } from './font-files.mjs';

const urls = (page) => fontAddresses(page).map(({ url }) => url);

test('counts nothing on a page with no font', () => {
  assert.deepEqual(
    urls({ html: '<p>Pie</p>', sheets: [{ from: 'styles.css', text: 'p{color:red}' }] }),
    [],
  );
});

test('counts every address a face names, in every sheet, quoted or not', () => {
  const sheet = `
    @font-face { font-family: A; src: url(a-latin.woff2) format('woff2'); unicode-range: U+0000-00FF; }
    @font-face { font-family: A; src: url("a-ext.woff2") format("woff2"); }
    p { background: url(not-a-font.png); }`;
  const inline = `@font-face{font-family:B;font-weight:400 700;src:url('/fonts/b.woff2') format('woff2'),url(/fonts/b.woff) format('woff')}`;
  assert.deepEqual(
    fontAddresses({
      html: '',
      sheets: [
        { from: 'media/styles.css', text: sheet },
        { from: 'document', text: inline },
      ],
    }),
    [
      { from: 'media/styles.css', url: 'a-latin.woff2' },
      { from: 'media/styles.css', url: 'a-ext.woff2' },
      { from: 'document', url: '/fonts/b.woff2' },
      { from: 'document', url: '/fonts/b.woff' },
    ],
  );
});

test('reads no face inside a comment', () => {
  assert.deepEqual(
    urls({ html: '', sheets: [{ from: 's.css', text: '/* @font-face { src: url(x.woff2) } */' }] }),
    [],
  );
});

test('counts a preloaded or prefetched font, and no other preload', () => {
  const html = `
    <link rel="preload" as="font" type="font/woff2" href="/fonts/c.woff2" crossorigin>
    <link rel="prefetch" as="font" href="/fonts/d.woff2">
    <link rel=preload as=style href="/styles.css">
    <link rel="stylesheet" href="/styles.css">`;
  assert.deepEqual(fontAddresses({ html, sheets: [] }), [
    { from: 'document', url: '/fonts/c.woff2' },
    { from: 'document', url: '/fonts/d.woff2' },
  ]);
});

test('counts a data: font as a file, and calls only another origin remote', () => {
  const text = `@font-face { src: url(data:font/woff2;base64,AAAA) }`;
  assert.deepEqual(urls({ html: '', sheets: [{ from: 's.css', text }] }), [
    'data:font/woff2;base64,AAAA',
  ]);
  assert.equal(isRemote('data:font/woff2;base64,AAAA'), false);
  assert.equal(isRemote('https://fonts.gstatic.com/x.woff2'), true);
  assert.equal(isRemote('//fonts.gstatic.com/x.woff2'), true);
  assert.equal(isRemote('/fonts/x.woff2'), false);
  assert.equal(isRemote('fonts/x.woff2'), false);
});
