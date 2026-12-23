import { THEME_COLOR_ROLES, THEME_SHARED_TOKENS } from '@pantrypress/ui/themes';
import { readFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';

/*
 * What happens on paper (PP7.9, RND-008): the one sheet that says it, for the print page's own look and for what every
 * page leaves off a printed sheet. It keeps the site's rules - the token contract and the fill hooks alone, breakpoints
 * only as container queries - and it is the only sheet with `@media print` rules, so there is one place to read.
 */

const POST = 'projects/pantrypress-site/src/app/post';
const HOOKS = ['--ring', '--link', '--quiet'];

const stripComments = (css: string): string => css.replace(/\/\*[\s\S]*?\*\//g, '');
const sheet = stripComments(readFileSync(`${POST}/print.css`, 'utf8'));
/** Every other sheet the site loads, so "the one place that says what happens on paper" is checked against all of them. */
const others = [
  'projects/pantrypress-ui/themes/src/styles/tokens.css',
  'projects/pantrypress-ui/themes/src/styles/reader.css',
  'projects/pantrypress-site/src/app/shell/shell.css',
  'projects/pantrypress-site/src/app/post/post.css',
  'projects/pantrypress-site/src/app/post/recipe.css',
  'projects/pantrypress-site/src/styles.css',
].map((file) => stripComments(readFileSync(file, 'utf8')));

describe('the print sheet', () => {
  it('reads the token contract alone', () => {
    const allowed = new Set<string>([
      ...THEME_COLOR_ROLES.map((role) => `--${role}`),
      ...THEME_SHARED_TOKENS,
      ...HOOKS,
    ]);
    const read = [...sheet.matchAll(/var\(\s*(--[\w-]+)/g)].map((match) => match[1]);
    expect(read.length).toBeGreaterThan(0);
    expect([...new Set(read.filter((name) => !allowed.has(name)))]).toEqual([]);
    expect(sheet).not.toMatch(/--[LD]-/);
  });

  it('sets no custom property', () => {
    expect([...sheet.matchAll(/(?:^|[;{\s])(--[\w-]+)\s*:/g)].map((m) => m[1])).toEqual([]);
  });

  it('is the only sheet of the site that says what happens on paper', () => {
    expect(sheet).toContain('@media print {');
    for (const other of others) {
      expect(other).not.toContain('@media print');
    }
  });

  it('prints the recipe and nothing around it (RND-008)', () => {
    const print = sheet.slice(sheet.indexOf('@media print {'));
    const hidden = /([^{}]+)\{\s*display: none;/.exec(print)![1];
    // The switch itself, the frame's skip link, the jump button, the card's controls, its print link, and every place a
    // later phase fills: none of them is the recipe.
    for (const part of [
      '.pps-print__switch',
      '.pps-skip',
      '.pps-post__actions',
      '.pps-recipe__tools',
      '.pps-recipe__actions',
      '.pps-slot',
    ]) {
      expect(hidden, part).toContain(part);
    }
  });

  it('lays the card in one column on paper, and keeps its parts whole', () => {
    const print = sheet.slice(sheet.indexOf('@media print {'));
    expect(print).toMatch(/\.pps-recipe__body,?[\s\S]{0,80}display: block;/);
    // A line or a step split across a sheet is a recipe a reader loses their place in - but never a whole list, which
    // would push a long method to the next sheet and leave half of this one empty (RND-008's one or two).
    const kept = /([^{}]+)\{\s*break-inside: avoid;/.exec(print)![1];
    expect(kept).toContain('.pps-recipe__steps li');
    expect(kept).toContain('.pps-recipe__lines li');
    expect(kept).not.toMatch(/\.pps-recipe__lines,/);
    expect(kept).not.toMatch(/\.pps-recipe__steps,/);
    expect(print).toContain('break-after: avoid;');
  });

  it('draws on paper everything a fill says on screen, because a printer drops fills', () => {
    const print = sheet.slice(sheet.indexOf('@media print {'));
    // A step's number is the brand's ink on the brand's fill; on paper it would be white on white.
    const number = /\.pps-recipe__steps li::before \{([^}]+)\}/.exec(print)![1];
    expect(number).toContain('background: none;');
    expect(number).toContain('color: var(--ink);');
    expect(number).toMatch(/content: counter\(pps-step\)/);
    // The nutrients are set apart by a rule instead of their raised ground.
    const nutrient = /\.pps-recipe__nutrient \{\s*border[^}]+\}/.exec(print)![0];
    expect(nutrient).toContain('background: none;');
    expect(nutrient).toContain('border: 1px solid var(--line);');
  });

  it('keeps cook mode’s larger type off the paper, not only its button', () => {
    const print = sheet.slice(sheet.indexOf('@media print {'));
    expect(print).toContain("[data-cook='on']");
    expect(/\[data-cook='on'\][^{]*\{([^}]+)\}/.exec(print)![1]).toContain('font-size: inherit;');
  });

  it('leaves the foot’s quieter headings alone on paper', () => {
    const print = sheet.slice(sheet.indexOf('@media print {'));
    expect(print).toContain('.pps-recipe__part:not(.pps-recipe__part--minor)');
  });

  it('gives the printed card one gutter, so nothing sits against a rule', () => {
    const print = sheet.slice(sheet.indexOf('@media print {'));
    const gutter = /([^{}]+)\{\s*padding: 10px 12px;/.exec(print)![1];
    for (const part of [
      '.pps-recipe__head',
      '.pps-recipe__column',
      '.pps-recipe__fact',
      '.pps-recipe__meta',
      '.pps-recipe__disclaimer',
    ]) {
      expect(gutter, part).toContain(part);
    }
  });

  it('switches the photo off with the browser’s own checkbox, and no script', () => {
    expect(sheet).toContain(
      '.pps-print:has(#print-photo:not(:checked)) .pps-recipe__photo {\n  display: none;\n}',
    );
  });

  it('draws one focus ring, on the one control the page writes', () => {
    const outlines = [...sheet.matchAll(/outline:\s*([^;]+);/g)].map((match) => match[1].trim());
    expect(outlines).toEqual(['2px solid var(--ring, var(--accent-text))']);
    expect(/([^{}]+)\{\s*outline:/.exec(sheet)![1]).toContain('.pps-print__switch input');
  });

  it('lays out by container queries on the site root alone', () => {
    // `@media print` is a paper rule, not a breakpoint: the sheet still has no width media query of its own.
    expect(sheet).not.toMatch(/@media\s*(?:screen|\()/);
    const containers = [...sheet.matchAll(/@container\s+([\w-]+)/g)].map((m) => m[1]);
    expect(containers.filter((name) => name !== 'site')).toEqual([]);
  });

  it('fits in 1,000 bytes gzip', () => {
    expect(gzipSync(Buffer.from(sheet.replace(/\s+/g, ' '))).length).toBeLessThanOrEqual(1_000);
  });
});
