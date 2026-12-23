import { readdirSync, readFileSync } from 'node:fs';
import { contrastRatio, inkOn, mix, towards } from '../../../testing/contrast';
import {
  hasLiteralColor,
  literalColor,
  namedColor,
  styleTextOf,
} from '../../../testing/literal-colors';
import { THEME_COLOR_ROLES, THEME_SHARED_TOKENS } from '../tokens';

// Tests run from src/web (the workspace root).
const SHEET = 'projects/pantrypress-ui/themes/src/styles/tokens.css';
const css = readFileSync(SHEET, 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** Every rule of a style sheet, at any depth, as its selector list (white space collapsed) and its declarations. */
function rules(sheet: string): { selector: string; declarations: Map<string, string> }[] {
  return [...sheet.matchAll(/(?<selector>[^{}]+)\{(?<body>[^{}]*)\}/g)].map((match) => {
    const declarations = new Map<string, string>();
    for (const part of match.groups!['body'].split(';')) {
      const colon = part.indexOf(':');
      if (colon > 0) {
        declarations.set(part.slice(0, colon).trim(), part.slice(colon + 1).trim());
      }
    }
    return { selector: match.groups!['selector'].replace(/\s+/g, ' ').trim(), declarations };
  });
}

/** Where each `@media prelude { … }` block starts and ends, outermost only. */
function mediaBlocks(): { prelude: string; start: number; open: number; end: number }[] {
  const blocks = [];
  for (const match of css.matchAll(/@media\s+([^{]+)\{/g)) {
    const open = match.index + match[0].length - 1;
    let depth = 0;
    for (let i = open; i < css.length; i++) {
      if (css[i] === '{') depth++;
      if (css[i] === '}' && --depth === 0) {
        blocks.push({
          prelude: match[1].replace(/\s+/g, ' ').trim(),
          start: match.index,
          open,
          end: i,
        });
        break;
      }
    }
  }
  return blocks;
}

/** The text inside `@media <prelude> { … }`, or none. */
function media(prelude: string): string {
  const block = mediaBlocks().find((b) => b.prelude === prelude);
  return block ? css.slice(block.open + 1, block.end) : '';
}

/** The sheet with every `@media` block taken out: what holds on every medium, paper included. */
function everywhere(): string {
  let out = css;
  for (const block of mediaBlocks().reverse()) {
    out = out.slice(0, block.start) + out.slice(block.end + 1);
  }
  return out;
}

/**
 * The declarations of the one rule with exactly this selector list, or none. Lookups never throw while the file loads,
 * so a missing or repeated rule fails the test that names the sheet's rules, not the whole file.
 */
function rule(selector: string, within = css): Map<string, string> {
  const found = rules(within).filter((r) => r.selector === selector);
  return found.length === 1 ? found[0].declarations : new Map();
}

const DEFAULTS = ':where(.site)';
const AUTO = ".site:not([data-mode]), .site[data-mode='auto']";
const defaults = rule(DEFAULTS);
const light = rule('.site');
const SCREEN = 'screen';
const SCREEN_DARK = 'screen and (prefers-color-scheme: dark)';
const dark = rule(".site[data-mode='dark']", media(SCREEN));
const auto = rule(AUTO, media(SCREEN_DARK));

const roles: readonly string[] = THEME_COLOR_ROLES;
const value = (mode: 'L' | 'D', role: string): string => defaults.get(`--${mode}-${role}`) ?? '';

/*
 * The Market preset's inputs (customization spec 7.3) and the white tone (5.2). The defaults must be what spec 5.4 derives
 * from them, with PP7.4's amendment: dark accent and accent-text must clear the surface as well as the page, because
 * tip labels, and links in callouts, sit on the surface (bg alone left them at 4.15:1 in dark mode on every tone).
 */
const MARKET = { brand: '#2f6b3a', highlight: '#f2c94c' };
const WHITE_TONE = {
  L: { bg: '#ffffff', surface: '#f4f4f1', ink: '#1c1c1c', muted: '#5c5c5c', line: '#e2e2de' },
  D: { bg: '#131313', surface: '#1d1d1d', ink: '#ececec', muted: '#a3a3a3', line: '#2e2e2e' },
};

function derive(mode: 'L' | 'D'): Record<string, string> {
  const tone = WHITE_TONE[mode];
  const grounds = [tone.bg, tone.surface];
  const accent = mode === 'L' ? MARKET.brand : towards(MARKET.brand, '#ffffff', grounds, 3);
  return {
    ...tone,
    accent,
    'accent-ink': inkOn(accent),
    'accent-text': towards(MARKET.brand, mode === 'L' ? '#000000' : '#ffffff', grounds, 4.5),
    hl: MARKET.highlight,
    'hl-ink': inkOn(MARKET.highlight),
  };
}

const grounds = ['bg', 'surface'];
/*
 * What each role must reach, and on what (WCAG 2.2 AA; spec CUS-STD-05). Words on either ground 4.5:1; the accent as a
 * fill, a control's only boundary, 3:1 on either ground; each ink on its own fill 4.5:1. A focus ring is drawn in the
 * ink of what it sits on (design-system.md) - accent-text on a ground, accent-ink inside an accent fill, hl-ink inside a
 * highlight - so these same pairs cover its 3:1. Never accent-text on the accent fill: in light mode they are one color.
 */
const pairs: { fg: string; bg: string; min: number }[] = [
  ...grounds.flatMap((bg) => ['ink', 'muted', 'accent-text'].map((fg) => ({ fg, bg, min: 4.5 }))),
  ...grounds.map((bg) => ({ fg: 'accent', bg, min: 3 })),
  { fg: 'accent-ink', bg: 'accent', min: 4.5 },
  { fg: 'hl-ink', bg: 'hl', min: 4.5 },
];
/*
 * Roles no pair measures on a ground, and why. `line` draws rules and dividers, which are decoration (WCAG 1.4.11 sets
 * no floor); a control's boundary is drawn in `muted` or `accent`, never `line` (PP7.4a). `hl` is a fill read only with
 * its own ink, measured above; anything drawn in `hl` alone that carries meaning, such as rating stars, needs an outline
 * that is measured (PP12).
 */
const exempt = ['line', 'hl'];

describe('@pantrypress/ui/themes tokens', () => {
  it('declares exactly the contract: a light and dark value for every color role, and the shared tokens', () => {
    const expected = [
      ...roles.flatMap((role) => [`--L-${role}`, `--D-${role}`]),
      ...THEME_SHARED_TOKENS,
    ];
    expect([...defaults.keys()].sort()).toEqual([...expected].sort());
  });

  it('declares its defaults only where they count for nothing, so a snapshot always wins', () => {
    const declaring = rules(css)
      .filter(({ declarations }) =>
        [...declarations.keys()].some(
          (name) =>
            /^--[LD]-/.test(name) || (THEME_SHARED_TOKENS as readonly string[]).includes(name),
        ),
      )
      .map(({ selector }) => selector);
    expect(declaring).toEqual([DEFAULTS]);
  });

  it('keeps every value an opaque lower-case hex, so it can be measured', () => {
    for (const role of roles) {
      for (const mode of ['L', 'D'] as const) {
        expect(value(mode, role), `--${mode}-${role}`).toMatch(/^#[0-9a-f]{6}$/);
      }
    }
  });

  it.each([
    ['light', light, 'L', 'light'],
    ['dark', dark, 'D', 'dark'],
    ['auto, when the reader prefers dark', auto, 'D', 'dark'],
  ] as const)('switches every role and the color scheme in %s mode', (_, set, mode, scheme) => {
    expect(set.get('color-scheme')).toBe(scheme);
    const active = [...set.keys()].filter((name) => name.startsWith('--'));
    expect(active.sort()).toEqual(roles.map((role) => `--${role}`).sort());
    for (const role of roles) {
      expect(set.get(`--${role}`)).toBe(`var(--${mode}-${role})`);
    }
  });

  it('chooses light for the site root alone, and dark only for dark or for auto and no mode at all', () => {
    const selectors = rules(css).map(({ selector }) => selector);
    expect(selectors).toEqual([DEFAULTS, '.site', ".site[data-mode='dark']", AUTO]);
    expect(mediaBlocks().map(({ prelude }) => prelude)).toEqual([SCREEN, SCREEN_DARK]);
  });

  it('keeps a printed page light whatever the mode: dark and auto hold only on a screen', () => {
    const onPaper = rules(everywhere());
    expect(onPaper.map(({ selector }) => selector)).toEqual([DEFAULTS, '.site']);
    expect(onPaper[1].declarations.get('color-scheme')).toBe('light');
  });

  it('puts dark and auto after light', () => {
    const lightAt = css.search(/(?:^|\})\s*\.site\s*\{/);
    expect(lightAt).toBeGreaterThanOrEqual(0);
    for (const { start } of mediaBlocks()) {
      expect(start).toBeGreaterThan(lightAt);
    }
  });

  it('measures every color role, or names it as exempt', () => {
    const measured = new Set(pairs.flatMap(({ fg, bg }) => [fg, bg]));
    expect(roles.filter((role) => !measured.has(role) && !exempt.includes(role))).toEqual([]);
    for (const role of exempt) {
      expect(roles).toContain(role);
    }
  });

  it.each([
    ['light', 'L'],
    ['dark', 'D'],
  ] as const)('meets WCAG 2.2 AA contrast in %s mode', (_, mode) => {
    const failures = pairs
      .map(({ fg, bg, min }) => ({
        fg,
        bg,
        min,
        ratio: contrastRatio(value(mode, fg), value(mode, bg)),
      }))
      .filter(({ ratio, min }) => ratio < min)
      .map(({ fg, bg, min, ratio }) => `${fg} on ${bg}: ${ratio.toFixed(2)} < ${min}`);
    expect(failures).toEqual([]);
  });

  it.each([
    ['light', 'L'],
    ['dark', 'D'],
  ] as const)('holds the Market preset as spec 5.4 derives it, in %s mode', (_, mode) => {
    const derived = derive(mode);
    for (const role of roles) {
      expect(value(mode, role), `--${mode}-${role}`).toBe(derived[role]);
    }
  });

  it('holds the Market preset’s shared tokens (spec 4.2, 6.1, 7.3)', () => {
    expect(
      Object.fromEntries(THEME_SHARED_TOKENS.map((name) => [name, defaults.get(name)])),
    ).toEqual({
      '--f-display': "'Bricolage Grotesque', system-ui, sans-serif",
      '--f-body': 'Literata, Georgia, serif',
      '--display-weight': '800',
      '--display-track': '-0.02em',
      '--base': '17px',
      '--hscale': '1',
      '--r': '10px',
      '--img-r': '10px',
      '--measure': '720px',
    });
  });

  it('writes literal colors only as light and dark values', () => {
    const offenders = css
      .split(/[;{}]/)
      .map((declaration) => declaration.trim())
      .filter(
        (declaration) =>
          literalColor.test(declaration) ||
          namedColor.test(declaration.slice(declaration.indexOf(':') + 1)) ||
          /\b(?:transparent|currentcolor)\b/i.test(declaration),
      )
      .filter((declaration) => !/^--[LD]-[a-z][a-z0-9-]*\s*:/.test(declaration));
    expect(offenders).toEqual([]);
  });

  it('keeps literal colors out of every other style source of the entry point and the public site', () => {
    const roots = ['projects/pantrypress-ui/themes', 'projects/pantrypress-site/src'];
    const sources = roots
      .flatMap((dir) =>
        readdirSync(dir, { recursive: true, encoding: 'utf8' }).map((file) =>
          `${dir}/${file}`.replace(/\\/g, '/'),
        ),
      )
      .filter((file) => /\.(?:css|scss|html|ts)$/.test(file) && !file.endsWith('.spec.ts'))
      // Page data's generated examples hold a snapshot's colors as data (PP7.2b), never as a style.
      .filter((file) => file !== SHEET && !file.includes('/page-data/generated/'));
    expect(sources).toContain('projects/pantrypress-site/src/styles.css');
    const offenders = sources.filter((file) => {
      return hasLiteralColor(file, readFileSync(file, 'utf8'));
    });
    expect(offenders).toEqual([]);
  });

  it('catches a color in a template or a component’s styles, and never a fragment link', () => {
    const colored: [string, string][] = [
      ['card.html', '<p style="color: red">x</p>'],
      ['card.ts', 'template: `<p [style.background-color]="\'teal\'">x</p>`'],
      ['card.ts', 'styles: `:host { border-color: Navy; }`'],
      ['card.ts', "const ring = '#fff';"],
      ['reader.css', '.x { color: tomato; }'],
      ['card.ts', "host: { '[style.color]': \"'red'\" }"],
      ['card.html', '<p [ngStyle]="{ color: \'olive\' }">x</p>'],
      ['card.html', '<p [style]="\'color: maroon\'">x</p>'],
      ['card.ts', "styles: [':host { display: block; }', ':host p { color: Purple; }']"],
      ['icon.html', '<svg><path fill="black" stroke="white" /></svg>'],
    ];
    for (const [file, text] of colored) {
      expect(hasLiteralColor(file, text), text).toBe(true);
    }
    const clean: [string, string][] = [
      ['card.html', '<a href="#feed">Feed</a> <a href=\'#decaf\'>Decaf</a>'],
      ['card.html', '<p style="display: none">x</p>'],
      ['card.ts', 'template: `<p class="red">The red pepper</p>`'],
      ['card.ts', 'styles: `:host { color: var(--ink); }`'],
      ['card.html', '<button>2&#215;</button> <span>&#x2192;</span>'],
      ['icon.html', '<svg><path fill="none" stroke="currentColor" /></svg>'],
    ];
    for (const [file, text] of clean) {
      expect(hasLiteralColor(file, text), text).toBe(false);
    }
    expect(styleTextOf('a.css', 'p{}')).toBe('p{}');
  });

  it('loads no font and imports nothing', () => {
    expect(css).not.toMatch(/@font-face|@import|url\(/i);
  });
});

describe('the spec 5.3 color steps the defaults are checked with', () => {
  it('mixes per channel, rounded', () => {
    expect(mix('#000000', '#ffffff', 0.5)).toBe('#808080');
    expect(mix('#2f6b3a', '#ffffff', 0)).toBe('#2f6b3a');
    expect(mix('#2f6b3a', '#ffffff', 1)).toBe('#ffffff');
  });

  it('stops at the first step that clears every ground, and at the target if none does', () => {
    expect(towards('#2f6b3a', '#000000', ['#ffffff'], 4.5)).toBe('#2f6b3a');
    expect(towards('#808080', '#ffffff', ['#ffffff'], 4.5)).toBe('#ffffff');
  });

  it('is why the amendment exists: against the page alone, dark accent-text fails on the surface', () => {
    const pageOnly = towards(MARKET.brand, '#ffffff', [WHITE_TONE.D.bg], 4.5);
    expect(pageOnly).toBe('#598961');
    expect(contrastRatio(pageOnly, WHITE_TONE.D.surface)).toBeLessThan(4.5);
  });

  it('chooses white or near-black ink, whichever reads better', () => {
    expect(inkOn('#2f6b3a')).toBe('#ffffff');
    expect(inkOn('#f2c94c')).toBe('#141414');
  });
});
