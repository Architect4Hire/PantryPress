import { readFileSync } from 'node:fs';
import { colorScheme, documentLanguage, SITE_ATTRIBUTES, siteAttributes } from './site-attributes';

describe('the site root’s attributes', () => {
  it('are the option attributes design-system.md lists, no more', () => {
    const rule = readFileSync('../../.claude/rules/design-system.md', 'utf8');
    const listed =
      /Options are expressed as `data-\*` attributes on the site root \(([^)]+)\)/.exec(rule);
    expect(listed).not.toBeNull();
    const names = [...listed![1].matchAll(/`(data-[a-z]+)`/g)].map((m) => m[1]);
    expect([...SITE_ATTRIBUTES].sort()).toEqual(names.sort());
  });

  it('keep a well-formed value of an allowed name and drop everything else', () => {
    expect(
      siteAttributes({
        'data-mode': 'dark',
        'data-header': 'split',
        'data-layout': 'Right',
        'data-card': 'index card',
        'data-btn': '-pill',
        'data-steps': 'circle--two',
        'data-texture': '',
        'data-mark': 'stamp',
        'data-fonts': 'theme',
        onclick: 'x',
      }),
    ).toEqual({
      'data-mode': 'dark',
      'data-header': 'split',
      'data-layout': null,
      'data-hero': null,
      'data-card': null,
      'data-steps': null,
      'data-btn': null,
      'data-texture': null,
      'data-mark': 'stamp',
    });
  });

  it('never read a name from the prototype', () => {
    const inherited = Object.create({ 'data-mode': 'dark' }) as Record<string, string>;
    expect(siteAttributes(inherited)['data-mode']).toBeNull();
  });
});

describe('the color scheme', () => {
  it('reads the mode as the token sheet does: none and auto follow the reader, anything unknown is light', () => {
    expect(colorScheme(null)).toBe('light dark');
    expect(colorScheme('auto')).toBe('light dark');
    expect(colorScheme('dark')).toBe('dark');
    expect(colorScheme('light')).toBe('light');
    expect(colorScheme('sepia')).toBe('light');
  });
});

describe("the document's language", () => {
  it('is the locale when it has a language tag’s form', () => {
    expect(documentLanguage('en-US')).toBe('en-US');
    expect(documentLanguage('fr')).toBe('fr');
    expect(documentLanguage('zh-Hant-TW')).toBe('zh-Hant-TW');
  });

  it('is nothing for anything else', () => {
    for (const locale of ['', 'e', 'en_US', 'en-', 'en US', '"><x', 'english']) {
      expect(documentLanguage(locale), locale).toBeNull();
    }
  });
});
