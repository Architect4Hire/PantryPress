import { THEME_COLOR_ROLES, THEME_SHARED_TOKENS } from '@pantrypress/ui/themes';
import { readFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';

/*
 * The post page's style sheet (PP7.6) keeps the frame's rules (PP7.5): the token contract and the fill hooks alone, the
 * hooks only read, one focus ring on every link the page writes or the body holds, and breakpoints only as container
 * queries on the site root. Literal colors are refused for every source of the public site by the themes token spec.
 */

const POST = 'projects/pantrypress-site/src/app/post';
const HOOKS = ['--ring', '--link', '--quiet'];

const stripComments = (css: string): string => css.replace(/\/\*[\s\S]*?\*\//g, '');
const sheet = stripComments(readFileSync(`${POST}/post.css`, 'utf8'));

describe("the post page's style sheet", () => {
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

  it('draws one focus ring, on the breadcrumb’s links and the body’s', () => {
    const outlines = [...sheet.matchAll(/outline:\s*([^;]+);/g)].map((match) => match[1].trim());
    expect(outlines).toEqual(['2px solid var(--ring, var(--accent-text))']);
    const ringed = /([^{}]+)\{\s*outline:/.exec(sheet)![1];
    expect(ringed).toContain('.pps-crumbs__link:focus-visible');
    expect(ringed).toContain('.pps-prose a:focus-visible');
  });

  it('underlines the body’s links, whose color alone is not enough against its words', () => {
    expect(sheet).toMatch(/\.pps-prose a\s*\{[^}]*text-decoration:\s*underline;/);
  });

  it('styles every block the renderer writes', () => {
    for (const selector of [
      '.pps-prose h2',
      '.pps-prose h3',
      '.pps-prose blockquote',
      '.pps-prose hr',
      '.pps-prose aside',
      '.pps-prose aside > p:first-child strong',
      '.pps-prose figure.gallery',
      '.pps-prose figure.video iframe',
      '.pps-prose img',
    ]) {
      expect(sheet, selector).toContain(`${selector} {`);
    }
  });

  it('lays out by container queries on the site root alone', () => {
    expect(sheet).not.toMatch(/@media/);
    expect(sheet).toMatch(/\dcqi\b/);
  });

  // RND-007: 90.0% of the budget was used at PP7.5.
  it('fits in 1,500 bytes gzip', () => {
    expect(gzipSync(Buffer.from(sheet.replace(/\s+/g, ' '))).length).toBeLessThanOrEqual(1_500);
  });
});
