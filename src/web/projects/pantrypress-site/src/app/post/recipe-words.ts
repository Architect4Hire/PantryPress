import { Nutrient, UnscaledReason } from '../page-data/generated/page-data';

/*
 * What the recipe card calls things (PP7.7, the PP4.9 hand-off). Recipes' Business writes amounts, durations, and the
 * yield; what each part, time, and nutrient is called, and the disclaimer, are the card's, and live here so one file
 * holds every English word a reader meets on a card. They are PantryPress's own English until page data carries words
 * in the site's language (PP11.8), so the card marks them `lang="en"` on a site in another language, as the post's
 * header does. The blogger's own words - the additional time's label, a group's heading, every line - are never here.
 */

/** A part's heading, in the order the card shows them. */
export const PART_HEADINGS = {
  ingredients: 'Ingredients',
  steps: 'Instructions',
  equipment: 'Equipment',
  notes: 'Notes',
  nutrition: 'Nutrition',
} as const;

/** The times row's own labels; the additional time's is the blogger's, and the yield's is `MAKES`. */
export const TIME_LABELS = { prep: 'Prep', cook: 'Cook', total: 'Total' } as const;

/** The yield's label in the times row ("Makes 8 servings"). */
export const MAKES = 'Makes';

/** The card's byline, which reads as the post's does ("By Robin Baker"). */
export const BY = 'By';

/** The link to the recipe's print page (RND-008, PP7.9). */
export const PRINT = 'Print';

/**
 * What the recipe is filed under, each shown only when the blogger chose any (RND-004: only as entered). The allergens
 * are named `Contains`, the convention a label uses, because `Allergens` beside `Diet` - a property the recipe has -
 * can be read as the opposite of what it says, as a list of what the recipe is free from.
 */
export const FILING_LABELS = {
  courses: 'Course',
  cuisines: 'Cuisine',
  diets: 'Diet',
  allergens: 'Contains',
} as const;

/** The nutrients as a label names them (PP4.13a's words, without the unit, which page data carries per fact). */
export const NUTRIENT_NAMES: Readonly<Record<Nutrient, string>> = {
  calories: 'Calories',
  fat: 'Fat',
  'saturated-fat': 'Saturated fat',
  'trans-fat': 'Trans fat',
  'unsaturated-fat': 'Unsaturated fat',
  cholesterol: 'Cholesterol',
  sodium: 'Sodium',
  carbohydrate: 'Carbohydrates',
  fiber: 'Fiber',
  sugar: 'Sugar',
  protein: 'Protein',
};

/** The serving the nutrition is for, when the blogger said. */
export const SERVING_SIZE = 'Serving size';

/** An amount shown is not the exact one (`CardYield.IsRounded`, `CardIngredientLine.IsRounded`). */
export const ROUNDED = '(rounded)';

/** What the shown variant would have done to a line: changed its amounts, or only written them in the other system. */
export type VariantChange = 'scaled' | 'converted';

/**
 * Why a line is as the blogger wrote it in a variant that would otherwise have changed it (RCP-004, RCP-005). Said in
 * the reader's terms - what happened to the line - not the blogger's ("we couldn't read this line", the editor's words
 * for the same flags), and in terms of what this variant would have done: a size changes amounts, a unit system only
 * writes them again, and a reader told a line was "not scaled" on a 1× metric card would be told the wrong thing. Shown
 * only where it tells the reader something: at 1× as written nothing was going to change, so no flag is shown at all.
 */
export const UNSCALED_WORDS: Readonly<
  Record<UnscaledReason, Readonly<Record<VariantChange, string>>>
> = {
  unparsed: { scaled: '(not scaled)', converted: '(not converted)' },
  'other-amounts': {
    scaled: '(not scaled: it has another amount)',
    converted: '(not converted: it has another amount)',
  },
};

/**
 * The disclaimer (RCP-006, RND-004, CMP-005), shown whenever the card shows nutrition, diets, or allergens - never one
 * of the three without it. PantryPress estimates nothing and makes no health or allergen claim, so the card says both:
 * the figures and the labels are the blogger's own, and PantryPress is named as the party that neither worked them out
 * nor checked them, rather than left as "nothing here is a claim", which says whose claim it is not. The middle sentence
 * is there only when a diet or allergen label is, and the words it uses are the words the card labels them with.
 */
export const DISCLAIMER_NUTRITION = 'Nutrition is per serving, shown exactly as it was entered.';
export const DISCLAIMER_LABELS = "Diet and allergen labels are the author's own.";
export const DISCLAIMER_CLAIM = 'PantryPress does not work them out or check them.';
