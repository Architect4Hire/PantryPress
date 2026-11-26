import {
  RecipeContent,
  RecipeDetail,
  RecipeFraction,
  RecipePreview,
  RecipePreviewVariant,
} from '../../core/recipes/recipes-client';

/** A recipe as the API answers it, with a part of every kind this screen does not edit, for the specs. */
export function recipeDetail(extra: Partial<RecipeDetail> = {}): RecipeDetail {
  return {
    id: '3c1d6e0a-4b5f-4e2a-9d8c-7b6a5f4e3d2c',
    version: 'AAAAAAAAB9E=',
    title: 'Apple pie',
    summary: 'A deep-dish pie.',
    yield: { kind: 'amount', low: { numerator: 8, denominator: 1 }, high: null },
    yieldUnit: 'servings',
    prepMinutes: 30,
    cookMinutes: 75,
    additionalMinutes: null,
    additionalTimeLabel: null,
    videoUrl: null,
    nutrition: {
      servingSize: '1 slice',
      calories: 410.5,
      fatGrams: null,
      saturatedFatGrams: null,
      transFatGrams: null,
      unsaturatedFatGrams: null,
      cholesterolMilligrams: null,
      sodiumMilligrams: null,
      carbohydrateGrams: null,
      fiberGrams: null,
      sugarGrams: null,
      proteinGrams: null,
    },
    ingredientGroups: [
      {
        id: 'g1',
        heading: 'For the crust',
        lines: [
          {
            id: 'l1',
            originalText: '2 ½ cups flour',
            status: 'parsed',
            problem: null,
            quantity: { kind: 'amount', low: { numerator: 5, denominator: 2 }, high: null },
            quantitySpan: { start: 0, length: 3 },
            unitCode: 'cup',
            unitSpan: { start: 4, length: 4 },
            item: 'flour',
            note: null,
          },
        ],
      },
    ],
    stepGroups: [{ id: 's1', heading: null, steps: [{ id: 'st1', text: 'Make the crust.' }] }],
    equipment: ['9-inch pie dish'],
    notes: ['Keeps two days.'],
    keywords: ['pie', 'fall baking'],
    courses: ['dessert'],
    cuisines: ['american'],
    diets: [],
    allergens: [],
    createdAt: '2026-11-01T12:00:00Z',
    updatedAt: '2026-11-14T18:30:00Z',
    archivedAt: null,
    canEdit: true,
    ...extra,
  };
}

let minted = 0;

/**
 * A save's ingredients and steps as the server answers them (PP4.11): in the order sent, each keeping the id it was sent
 * with and a new part getting one. A line starting with `?` stands for one the parser cannot read.
 */
export function echoParts(
  content: RecipeContent,
): Pick<RecipeDetail, 'ingredientGroups' | 'stepGroups'> {
  const mint = (prefix: string) => `${prefix}-${(minted += 1)}`;
  return {
    ingredientGroups: content.ingredientGroups.map((group) => ({
      id: group.id ?? mint('g'),
      heading: group.heading,
      lines: group.lines.map((line) =>
        line.originalText.startsWith('?')
          ? {
              id: line.id ?? mint('l'),
              originalText: line.originalText,
              status: 'unparsed' as const,
              problem: 'unreadable-quantity' as const,
              quantity: null,
              quantitySpan: null,
              unitCode: null,
              unitSpan: null,
              item: null,
              note: null,
            }
          : {
              id: line.id ?? mint('l'),
              originalText: line.originalText,
              status: 'parsed' as const,
              problem: null,
              quantity: null,
              quantitySpan: null,
              unitCode: null,
              unitSpan: null,
              item: line.originalText,
              note: null,
            },
      ),
    })),
    stepGroups: content.stepGroups.map((group) => ({
      id: group.id ?? mint('sg'),
      heading: group.heading,
      steps: group.steps.map((step) => ({ id: step.id ?? mint('st'), text: step.text })),
    })),
  };
}

const FACTORS = [
  { numerator: 1, denominator: 2 },
  { numerator: 1, denominator: 1 },
  { numerator: 2, denominator: 1 },
  { numerator: 3, denominator: 1 },
];
const UNITS = ['as-written', 'us', 'metric'] as const;

/**
 * A recipe's preview as the server would answer it (PP4.15), marked so a spec can tell variants apart: each line reads
 * `[n/d units] words`, except at 1x as written, which is the blogger's own; a line starting with `?` is kept as written,
 * flagged, wherever it would change. Steps are as written, or `[units] words` converted.
 */
export function previewOf(
  recipe: RecipeDetail,
  extra: Partial<RecipePreview> & { servings?: number } = {},
): RecipePreview {
  const { servings, ...rest } = extra;
  const whole =
    recipe.yield?.kind === 'amount' &&
    recipe.yield.low !== null &&
    recipe.yield.low.denominator === 1
      ? recipe.yield.low.numerator
      : null;
  const sizes: { factor: RecipeFraction; servings: number | null }[] = FACTORS.map((factor) => ({
    factor,
    servings: null,
  }));
  if (servings !== undefined && whole !== null) {
    sizes.push({ factor: { numerator: servings, denominator: whole }, servings });
  }
  const variants: RecipePreviewVariant[] = sizes.flatMap((size) =>
    UNITS.map((units) => {
      const unchanged = size.factor.numerator === size.factor.denominator && units === 'as-written';
      const tag = `[${size.factor.numerator}/${size.factor.denominator} ${units}]`;
      return {
        factor: size.factor,
        servings: size.servings,
        units,
        yield:
          whole === null
            ? null
            : {
                text: `${(whole * size.factor.numerator) / size.factor.denominator} ${recipe.yieldUnit ?? ''}`.trim(),
                isRounded: false,
              },
        ingredientGroups: recipe.ingredientGroups.map((group) => ({
          id: group.id,
          heading: group.heading,
          lines: group.lines.map((line) => {
            const kept = line.originalText.startsWith('?');
            return {
              id: line.id,
              text: unchanged || kept ? line.originalText : `${tag} ${line.originalText}`,
              unscaled: kept && !unchanged ? ('unparsed' as const) : null,
              isRounded: false,
              isConverted: !kept && units !== 'as-written',
            };
          }),
        })),
      };
    }),
  );
  return {
    recipeId: recipe.id,
    version: recipe.version,
    offersServings: whole !== null,
    variants,
    steps: UNITS.map((units) => ({
      units,
      groups: recipe.stepGroups.map((group) => ({
        id: group.id,
        heading: group.heading,
        steps: group.steps.map((step) => ({
          id: step.id,
          text: units === 'as-written' ? step.text : `[${units}] ${step.text}`,
          isConverted: units !== 'as-written',
        })),
      })),
    })),
    issues: [
      { code: 'image-missing', severity: 'required', from: 'the-post' },
      { code: 'author-missing', severity: 'recommended', from: 'the-post' },
      { code: 'date-published-missing', severity: 'recommended', from: 'the-post' },
    ],
    ...rest,
  };
}
