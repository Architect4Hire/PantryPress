import { THEME_COLOR_ROLES, THEME_SHARED_TOKENS } from '@pantrypress/ui/themes';
import { readFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';

/*
 * The recipe card's style sheet (PP7.7) keeps the frame's rules (PP7.5, PP7.6): the token contract and the fill hooks
 * alone, the hooks only read, one focus ring on the one control the card writes, and breakpoints only as container
 * queries on the site root. Literal colors are refused for every source of the public site by the themes token spec.
 */

const POST = 'projects/pantrypress-site/src/app/post';
const HOOKS = ['--ring', '--link', '--quiet'];

const stripComments = (css: string): string => css.replace(/\/\*[\s\S]*?\*\//g, '');
const sheet = stripComments(readFileSync(`${POST}/recipe.css`, 'utf8'));
const post = stripComments(readFileSync(`${POST}/post.css`, 'utf8'));

describe("the recipe card's style sheet", () => {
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

  it('sets no custom property of its own, beyond the step counter', () => {
    expect([...sheet.matchAll(/(?:^|[;{\s])(--[\w-]+)\s*:/g)].map((m) => m[1])).toEqual([]);
  });

  it('draws no focus ring of its own: the card’s one control is a primitive, which carries its own', () => {
    expect([...sheet.matchAll(/outline:\s*([^;]+);/g)].map((m) => m[1].trim())).toEqual([]);
    expect(sheet).not.toContain('focus-visible');
    // reader.css rings .ppr-button, and the build loads it before this sheet (design-system.md: a primitive's styles
    // are its own sheet alone, so PP11.7's button styles are never shadowed by a page's copy of the ring).
    const reader = readFileSync('projects/pantrypress-ui/themes/src/styles/reader.css', 'utf8');
    expect(reader).toMatch(/\.ppr-button:focus-visible[^{]*\{[^}]*outline:/);
  });

  it('styles every part the card writes', () => {
    for (const selector of [
      '.pps-recipe',
      '.pps-recipe__head',
      '.pps-recipe__intro',
      '.pps-recipe__title',
      '.pps-recipe__summary',
      '.pps-recipe__by',
      '.pps-recipe__actions',
      '.pps-recipe__photo',
      '.pps-recipe__fact dt',
      '.pps-recipe__fact dd',
      '.pps-recipe__column',
      '.pps-recipe__part',
      '.pps-recipe__part--minor',
      '.pps-recipe__group',
      '.pps-recipe__lines',
      '.pps-recipe__steps',
      '.pps-recipe__steps li::before',
      '.pps-recipe__nutrient',
      '.pps-recipe__filed',
      '.pps-recipe__flag',
      '.pps-recipe__disclaimer',
    ]) {
      expect(sheet, selector).toContain(`${selector} {`);
    }
    for (const grid of [
      '.pps-recipe__times',
      '.pps-recipe__body',
      '.pps-recipe__foot',
      '.pps-recipe__nutrition',
      '.pps-recipe__meta',
    ]) {
      expect(sheet, grid).toContain(grid);
    }
  });

  it('sets the foot’s headings apart from the parts a reader cooks from', () => {
    const minor = /\.pps-recipe__part--minor \{([^}]+)\}/.exec(sheet)![1];
    expect(minor).toContain('text-transform: uppercase;');
    expect(minor).toContain('color: var(--quiet, var(--muted));');
    expect(minor).toMatch(/font-size: max\(13px/);
    expect(/\.pps-recipe__part \{([^}]+)\}/.exec(sheet)![1]).toContain(
      'font-size: calc(21px * var(--hscale));',
    );
  });

  it('writes a flag in the reading face wherever it sits, never the display face beside it', () => {
    const flag = /\.pps-recipe__flag \{([^}]+)\}/.exec(sheet)![1];
    expect(flag).toContain('font-family: var(--f-body);');
    expect(flag).toContain('text-transform: none;');
  });

  it('draws a step’s number in the brand fill’s own ink, the one number on a fill', () => {
    const circle = /\.pps-recipe__steps li::before \{([^}]+)\}/.exec(sheet)![1];
    expect(circle).toContain('background-color: var(--accent);');
    expect(circle).toContain('color: var(--accent-ink);');
    expect(circle).toContain('content: counter(pps-step);');
  });

  it('keeps the card’s rules out of the post’s sheet, so PP11.11 has one place to style', () => {
    expect(post).not.toContain('.pps-recipe');
  });

  it('lays out by container queries on the site root alone', () => {
    expect(sheet).not.toMatch(/@media/);
    expect([...sheet.matchAll(/@container\s+([\w-]+)/g)].map((m) => m[1])).toEqual(['site']);
  });

  // RND-007: the budget is checked whole by `npm run budget`; this keeps the card's own share small.
  it('fits in 1,500 bytes gzip', () => {
    expect(gzipSync(Buffer.from(sheet.replace(/\s+/g, ' '))).length).toBeLessThanOrEqual(1_500);
  });
});
