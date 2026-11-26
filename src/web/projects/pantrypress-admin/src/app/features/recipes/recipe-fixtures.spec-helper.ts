import { RecipeContent, RecipeDetail } from '../../core/recipes/recipes-client';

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
