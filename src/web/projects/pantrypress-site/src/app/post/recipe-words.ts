import { CardUnits, Nutrient, UnscaledReason } from '../page-data/generated/page-data';

/*
 * What the recipe card calls things (PP7.7, the PP4.9 hand-off). Recipes' Business writes amounts, durations, and the
 * yield; what each part, time, and nutrient is called, and the disclaimer, are the card's, and live here so one file
 * holds every English word a reader meets on a card. They are PantryPress's own English until page data carries words
 * in the site's language (PP11.8), so the card marks them `lang="en"` on a site in another language, as the post's
 * header does. The blogger's own words - the additional time's label, a group's heading, every line - are never here.
 */

/*
 * The controls (PP7.8). Each control is a group with a visible label, and an option whose visible words a screen reader
 * would read wrongly carries the right words beside them, never instead of them: an accessible name must still contain
 * the words a reader sees, so someone speaking to their browser can ask for what is written (WCAG 2.2 AA 2.5.3).
 */

/** The groups' own labels. "Size" rather than "Servings": its values are ½× and 1× as often as "12 servings". */
export const CONTROL_LABELS = { size: 'Size', units: 'Units', cook: 'Cook mode' } as const;

/**
 * What a size is called aloud, by its exact factor (`CardFactor.Value`), because "½×" and "1×" are read as "one half
 * multiplication sign" and "1 multiplied by". A size the blogger asked for by number already reads as what it is
 * ("12 servings"), and so does any factor not named here, which keeps its own words alone.
 */
export const SIZE_SPOKEN: Readonly<Record<string, string>> = {
  '1/2': 'half size',
  '1': 'original size',
  '2': 'double',
  '3': 'triple',
};

/** What each unit system is called, and - where its visible words are read wrongly - what it is called aloud. */
export const UNITS_WORDS: Readonly<Record<CardUnits, { label: string; spoken: string | null }>> = {
  'as-written': { label: 'As written', spoken: null },
  us: { label: 'US', spoken: 'US customary' },
  metric: { label: 'Metric', spoken: null },
};

/** Said beside the cook-mode toggle only while the browser is really holding the screen awake. */
export const SCREEN_STAYS_ON = 'Screen stays on';

/**
 * What a reader without JavaScript gets (PP7.2's question, answered at PP7.8). The controls are rendered by the server,
 * because the island wakes when one is used, so without JavaScript they are there and do nothing. Rather than leave that
 * silent, the card says it in a `<noscript>`, which needs no script, no inline style, and no CSP hash of its own. It is
 * said whenever a control is shown, cook mode alone included: every one of them is a button a press cannot answer, and
 * the size and the measures are both fixed, not only the size.
 */
export const NO_SCRIPT_NOTE =
  'Without JavaScript the recipe is shown at one size, in the measures the author wrote, and these buttons cannot' +
  ' answer.';

/** The same, for a recipe with one size in one unit system, where cook mode is the only control there is. */
export const NO_SCRIPT_NOTE_COOK_ONLY = 'Without JavaScript cook mode cannot answer.';

/*
 * The print page (PP7.9, RND-008): the card on paper, with a switch for its photo and, at the foot, where the recipe
 * came from, so paper off a printer leads back to the page it was printed from.
 */

/**
 * The switch for the recipe's photo. Named as the state it holds, not as an act: on a page whose purpose is printing, a
 * control reading "Print …" invites a press that prints nothing. It acts on the screen as well as the paper, so the
 * word covers both.
 */
export const PRINT_PHOTO = 'Include the photo';

/**
 * What the page says it is for. A reader arrives here by pressing Print on the card and must know what to do next; this
 * page holds no script, so it cannot open the browser's dialog itself (the mockup's print view did).
 */
export const PRINT_NOTE =
  'This page holds the recipe on its own. Print it with your browser’s print command.';

/** What the foot of a printed page says before the post's address. */
export const PRINT_FROM = 'From';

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
