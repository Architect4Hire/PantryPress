import {
  RecipeFraction,
  RecipeJsonLdIssue,
  RecipePreviewUnits,
  UnscaledReason,
} from '../../core/recipes/recipes-client';

/**
 * What the preview says about a recipe's search result (PP4.15, the PP4.10 hand-off), in plain words for each issue the
 * server names. The server decides what is missing, how much it matters, and who supplies it; these only word it, as a
 * thing the recipe lacks, never as a promise of what search will do. No "JSON-LD" or "schema" in anything a person reads.
 *
 * The recipe's own issues are whole sentences, listed. The post's are words for one sentence ("The post it's published in
 * gives it an author and a publish date."), except its photo, which a post may not have, so it is asked for on its own.
 */
export const ISSUE_WORDS: Readonly<Record<RecipeJsonLdIssue, string>> = {
  'image-missing': 'Add a photo of the finished dish to the post this recipe is published in.',
  'yield-missing-for-nutrition':
    'How much it makes. Nutrition is shown only beside the number of servings it is for.',
  'author-missing': 'an author',
  'date-published-missing': 'a publish date',
  'description-missing': 'A summary that describes the recipe.',
  'times-missing': 'How long it takes: a prep, cook, or additional time.',
  'prep-time-missing': 'A prep time, to go with the cook time.',
  'cook-time-missing': 'A cook time, to go with the prep time.',
  'yield-missing': 'How much it makes, like 8 servings.',
  'ingredients-missing': 'Ingredients.',
  'instructions-missing': 'Steps.',
  'category-missing': 'A course, like Dessert.',
  'cuisine-missing': 'A cuisine, like Italian.',
  'keywords-missing': 'Keywords, other than the course and cuisine.',
  'calories-missing': 'Calories per serving, if you know them.',
  'video-not-described': "Your video shows on the page. Search results can't show it yet.",
};

/** Issues of the post's that are one word each in its sentence; the photo is asked for on its own. */
export const POST_GIVES: readonly RecipeJsonLdIssue[] = [
  'author-missing',
  'date-published-missing',
];

/**
 * Issues nothing on this screen can close: said once, as a fact, and never listed as a thing to do, so a recipe that has
 * everything else still reads as complete.
 */
export const NOT_YET: readonly RecipeJsonLdIssue[] = ['video-not-described'];

/** Why a line stays as the blogger wrote it, in a variant that would otherwise change it (RCP-004, RCP-005). */
export const UNSCALED_WORDS: Readonly<Record<UnscaledReason, string>> = {
  unparsed: "Kept as you wrote it: we couldn't read this line.",
  'other-amounts':
    'Kept as you wrote it: it has another amount in it, so changing only one would be wrong.',
};

export const UNITS_WORDS: Readonly<Record<RecipePreviewUnits, string>> = {
  'as-written': 'As written',
  us: 'US cups and °F',
  metric: 'Metric grams and °C',
};

/** The fixed sizes a recipe card offers, as the server orders them. */
export type FixedSize = 'half' | 'one' | 'two' | 'three';

/**
 * Each size's name leads with a word, since a screen reader may read "×" as a letter or a sign; the announcer says the
 * word alone.
 */
export const SIZES: readonly {
  readonly size: FixedSize;
  readonly label: string;
  readonly spoken: string;
  readonly factor: RecipeFraction;
}[] = [
  {
    size: 'half',
    label: 'Half (½×)',
    spoken: 'half size',
    factor: { numerator: 1, denominator: 2 },
  },
  {
    size: 'one',
    label: 'Original (1×)',
    spoken: 'original size',
    factor: { numerator: 1, denominator: 1 },
  },
  { size: 'two', label: 'Double (2×)', spoken: 'double', factor: { numerator: 2, denominator: 1 } },
  {
    size: 'three',
    label: 'Triple (3×)',
    spoken: 'triple',
    factor: { numerator: 3, denominator: 1 },
  },
];

/** "an author and a publish date", for the post's sentence. */
export function listed(items: readonly string[]): string {
  if (items.length <= 1) {
    return items.join('');
  }
  if (items.length === 2) {
    return `${items[0]} and ${items[1]}`;
  }
  return `${items.slice(0, -1).join(', ')}, and ${items[items.length - 1]}`;
}
