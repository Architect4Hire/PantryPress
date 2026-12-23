import { THEME_COLOR_ROLES, THEME_SHARED_TOKENS } from '@pantrypress/ui/themes';
import { readdirSync, readFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';

/*
 * The frame's style sheet (PP7.5) keeps the rules the reader primitives keep (PP7.4a): the token contract alone, the
 * fill hooks only read here, never set (a fill context sets them), and one focus ring - on every link the frame writes.
 * Literal colors are refused for every source of the public site by the themes token spec.
 */

const SHELL = 'projects/pantrypress-site/src/app/shell';
const HOOKS = ['--ring', '--link', '--quiet'];

const stripComments = (css: string): string => css.replace(/\/\*[\s\S]*?\*\//g, '');
const sheet = stripComments(readFileSync(`${SHELL}/shell.css`, 'utf8'));

describe("the site frame's style sheet", () => {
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

  it('sets no custom property: a fill context sets the hooks, a snapshot the tokens', () => {
    expect([...sheet.matchAll(/(?:^|[;{\s])(--[\w-]+)\s*:/g)].map((m) => m[1])).toEqual([]);
  });

  it('draws one focus ring, and draws it on every link the frame writes', () => {
    const outlines = [...sheet.matchAll(/outline:\s*([^;]+);/g)].map((match) => match[1].trim());
    expect(outlines).toEqual(['2px solid var(--ring, var(--accent-text))']);
    const ringed = /([^{}]+)\{\s*outline:/.exec(sheet)![1];
    const templates = readdirSync(SHELL)
      .filter((file) => file.endsWith('.ts') && !file.endsWith('.spec.ts'))
      .map((file) => readFileSync(`${SHELL}/${file}`, 'utf8'))
      .join('\n');
    const linkClasses = [...templates.matchAll(/<a\b[^>]*\bclass="([\w-]+)"/g)].map((m) => m[1]);
    expect(linkClasses.length).toBe(5);
    for (const name of linkClasses) {
      expect(ringed, name).toContain(`.${name}:focus-visible`);
    }
  });

  it('lays out by container queries on the site root alone', () => {
    expect(sheet).not.toMatch(/@media/);
    const queries = [...sheet.matchAll(/@container\s+([^{]+)\{/g)].map((m) => m[1].trim());
    expect(queries.length).toBeGreaterThan(0);
    for (const query of queries) {
      expect(query).toMatch(/^site \(width (?:<|>=) \d+px\)$/);
    }
    expect(sheet).toMatch(/\.site\s*\{[^}]*container:\s*site \/ inline-size;/);
  });

  // RND-007: the site's page used 85.7% of its budget at PP7.4a.
  it('fits in 1,500 bytes gzip', () => {
    expect(gzipSync(Buffer.from(sheet.replace(/\s+/g, ' '))).length).toBeLessThanOrEqual(1_500);
  });
});
