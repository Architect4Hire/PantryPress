import { readdirSync, readFileSync } from 'node:fs';
import { gzipSync } from 'node:zlib';
import { THEME_COLOR_ROLES, THEME_SHARED_TOKENS } from '../tokens';

// PP7.4a's rules for the reader primitives that no single render shows. Tests run from src/web.
const DIR = 'projects/pantrypress-ui/themes/src/primitives';
const STYLES = 'projects/pantrypress-ui/themes/src/styles';
const sources = readdirSync(DIR)
  .filter((file) => file.endsWith('.ts') && !file.endsWith('.spec.ts'))
  .map((file) => ({ file, text: readFileSync(`${DIR}/${file}`, 'utf8') }));
const stripComments = (text: string): string => text.replace(/\/\*[\s\S]*?\*\//g, '');
const reader = stripComments(readFileSync(`${STYLES}/reader.css`, 'utf8'));

/** The custom properties a context may set for what sits on it (design-system.md), always to a role. */
const CONTEXT = ['--ring', '--link', '--quiet'];

describe('the reader primitives', () => {
  it('are all here', () => {
    expect(sources.map(({ file }) => file).sort()).toEqual([
      'button.ts',
      'card.ts',
      'field.ts',
      'image.ts',
      'link.ts',
      'notice.ts',
      'pagination.ts',
    ]);
  });

  it('listen to nothing, so none ever needs hydrating', () => {
    // Outputs, host and template listeners in either quote, the renderer's and RxJS's listeners, render hooks and
    // effects, and a deferred block, which would make a primitive an island of its own.
    const listens = new RegExp(
      [
        String.raw`\boutput\s*[<(]`,
        '@Output',
        '@HostListener',
        'addEventListener',
        String.raw`\.listen\s*\(`,
        String.raw`\bRenderer2\b`,
        String.raw`\bfromEvent\b`,
        String.raw`\bafter(?:Next|Every)?Render\b`,
        String.raw`\beffect\s*\(`,
        String.raw`["']\([\w.:-]+\)["']\s*:`,
        String.raw`\(\w[\w.-]*\)\s*=\s*["']`,
        '@defer',
      ].join('|'),
    );
    for (const { file, text } of sources) {
      expect(stripComments(text), file).not.toMatch(listens);
    }
  });

  it('carry no styles of their own, so nothing is written inline or needs a CSP hash', () => {
    for (const { file, text } of sources) {
      expect(text, file).not.toMatch(/\bstyles\s*:|\bstyleUrls?\s*:/);
      for (const component of text.split('@Component(').slice(1)) {
        expect(component, file).toContain('encapsulation: ViewEncapsulation.None');
      }
    }
  });

  it('style themselves with the token contract alone', () => {
    const allowed = new Set<string>([
      ...THEME_COLOR_ROLES.map((role) => `--${role}`),
      ...THEME_SHARED_TOKENS,
      ...CONTEXT,
    ]);
    const read = [...reader.matchAll(/var\(\s*(--[\w-]+)/g)].map((match) => match[1]);
    expect(read.length).toBeGreaterThan(0);
    expect([...new Set(read.filter((name) => !allowed.has(name)))]).toEqual([]);
    expect(reader).not.toMatch(/--[LD]-/);
  });

  it('let a context set its ring and link only to a role, never to a color of its own', () => {
    const set = [...reader.matchAll(/(?:^|[;{\s])(--[\w-]+)\s*:\s*([^;}]+)/g)];
    expect(set.map(([, name]) => name).filter((name) => !CONTEXT.includes(name))).toEqual([]);
    for (const [, name, value] of set) {
      const role = /^var\(--([\w-]+)\)$/.exec(value.trim())?.[1];
      expect(THEME_COLOR_ROLES as readonly string[], `${name}: ${value}`).toContain(role);
    }
  });

  it('draw every focus ring from the ring, falling back to the links’ color', () => {
    const outlines = [...reader.matchAll(/outline:\s*([^;]+);/g)]
      .map((match) => match[1].trim())
      .filter((value) => value !== 'none');
    expect(outlines.length).toBeGreaterThan(0);
    for (const outline of outlines) {
      expect(outline).toBe('2px solid var(--ring, var(--accent-text))');
    }
  });

  // RND-007: at PP7.4a the site's page used 85.5% of its budget, so about 14.5 KB is left for the rest of the theme's
  // CSS, the primitives' script (first counted when PP7.5 renders one), and the islands.
  it('fit, with the tokens, in 3,000 bytes gzip', () => {
    const css = stripComments(readFileSync(`${STYLES}/tokens.css`, 'utf8')) + reader;
    const bytes = gzipSync(Buffer.from(css.replace(/\s+/g, ' '))).length;
    expect(bytes).toBeLessThanOrEqual(3_000);
  });
});
