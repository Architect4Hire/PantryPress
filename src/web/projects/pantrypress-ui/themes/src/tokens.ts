/*
 * The public token contract's names (customization spec 4.1 and 4.2, PP7.4). The theme snapshot fills them (PP11.4),
 * SSR writes them onto the site root (PP11.5), and styles/tokens.css gives each a default and a light and dark value.
 * Its spec and the site's hold the three to the same list.
 */

/** The color roles: each is --L-<role> and --D-<role>, and the mode chooses the active --<role> (spec 4.1, 4.3). */
export const THEME_COLOR_ROLES = [
  'bg',
  'surface',
  'ink',
  'muted',
  'line',
  'accent',
  'accent-ink',
  'accent-text',
  'hl',
  'hl-ink',
] as const;

/** The tokens that are the same in both modes, with their leading dashes (spec 4.2). */
export const THEME_SHARED_TOKENS = [
  '--f-display',
  '--f-body',
  '--display-weight',
  '--display-track',
  '--base',
  '--hscale',
  '--r',
  '--img-r',
  '--measure',
] as const;

export type ThemeColorRole = (typeof THEME_COLOR_ROLES)[number];
export type ThemeSharedToken = (typeof THEME_SHARED_TOKENS)[number];
