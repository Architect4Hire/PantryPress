/**
 * The option attributes the site root carries (THM-007, PP7.5): the names design-system.md lists, each written only when
 * page data gives it a value made of lower-case words joined by single hyphens, the form every option value has. Any
 * other name - the v1 `data-fonts` and `data-theme-name` the spec no longer builds, an event handler, a style - and any
 * other value is dropped, so page data can set nothing on the root but the options the style sheets read.
 */
export const SITE_ATTRIBUTES = [
  'data-mode',
  'data-header',
  'data-layout',
  'data-hero',
  'data-card',
  'data-steps',
  'data-btn',
  'data-texture',
  'data-mark',
] as const;

export type SiteAttribute = (typeof SITE_ATTRIBUTES)[number];

export type SiteAttributes = Readonly<Record<SiteAttribute, string | null>>;

const OPTION_VALUE = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;

/** The root's attributes from the theme's: each allowed name's value when it is well formed, else none. */
export function siteAttributes(given: Readonly<Record<string, string>>): SiteAttributes {
  const written = {} as Record<SiteAttribute, string | null>;
  for (const name of SITE_ATTRIBUTES) {
    const value = Object.hasOwn(given, name) ? given[name] : undefined;
    written[name] = typeof value === 'string' && OPTION_VALUE.test(value) ? value : null;
  }
  return written;
}

/**
 * The page's `color-scheme`, read the way the token sheet reads `data-mode` (PP7.4): no attribute or `auto` follows the
 * reader, `dark` is dark, and anything else is light. The style sheet's `color-scheme` on the root never reaches the
 * page's canvas or its scroll bars, so the document says it too.
 */
export function colorScheme(mode: string | null): 'light dark' | 'dark' | 'light' {
  if (mode === null || mode === 'auto') {
    return 'light dark';
  }
  return mode === 'dark' ? 'dark' : 'light';
}

const LANGUAGE_TAG = /^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*$/;

/** The site's locale as the document's language, when it has a language tag's form; null keeps the document's own. */
export function documentLanguage(locale: string): string | null {
  return LANGUAGE_TAG.test(locale) ? locale : null;
}

/**
 * The language to mark on the frame's own fixed words ("Skip to content", "Made with PantryPress"), which are English
 * until page data carries them in the site's language: none on an English site, `en` on any other, so a screen reader
 * reads them as English (WCAG 3.1.2). The menus' names ("Site", "Footer") cannot be marked apart from the blogger's words
 * inside them.
 */
export function fixedWordsLanguage(locale: string): 'en' | null {
  return /^en(?:-|$)/i.test(locale) ? null : 'en';
}
