/*
 * @pantrypress/ui/themes: the public-site entry point (PP-D07, PP-D08). SSR-safe reader components only; never imports
 * the admin entry point. The token contract's names are here (PP7.4) and its style sheet ships beside the package as
 * @pantrypress/ui/themes/tokens.css; reader primitives arrive in PP7.4a.
 */

export const PANTRYPRESS_THEMES_ENTRY_POINT = '@pantrypress/ui/themes';

export {
  THEME_COLOR_ROLES,
  THEME_SHARED_TOKENS,
  type ThemeColorRole,
  type ThemeSharedToken,
} from './tokens';
