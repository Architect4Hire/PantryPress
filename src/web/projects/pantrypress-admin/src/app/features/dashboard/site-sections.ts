import { PpIconName } from '@pantrypress/ui';

/** One part of a site's dashboard, as the shell's navigation lists it. */
export interface SiteSection {
  /** What the link says. */
  readonly label: string;
  /** Its address under `/dashboard/sites/{slug}`; empty is the site's own page. */
  readonly path: readonly string[];
  /** The icon beside the words, from the library's set; decoration only, so the words are the link's name. */
  readonly icon: PpIconName;
}

/**
 * The parts of a site's dashboard, in the order the navigation shows them (PP3.9). Only what exists is listed: each
 * prompt that adds a screen adds its entry here (posts, recipes, media, design, settings). The API decides who may use
 * each one; the navigation hides nothing by role.
 */
export const SITE_SECTIONS: readonly SiteSection[] = [
  { label: 'Overview', path: [], icon: 'overview' },
  { label: 'Posts', path: ['posts'], icon: 'posts' },
  { label: 'Recipes', path: ['recipes'], icon: 'recipes' },
  { label: 'Photos', path: ['media'], icon: 'media' },
];
