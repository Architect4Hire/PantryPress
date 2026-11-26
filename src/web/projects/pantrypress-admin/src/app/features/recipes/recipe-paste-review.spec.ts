import {
  PastedIngredientLine,
  PastedIngredientList,
  PastedStepList,
} from '../../core/recipes/recipes-client';
import { ingredientFlag, UNREAD_EFFECT } from './recipe-parse-problems';
import {
  chosen,
  chosenCount,
  ingredientReview,
  overLimit,
  readAsOf,
  stepReview,
  toggleHeading,
  toggleItem,
} from './recipe-paste-review';

const parsed = (
  originalText: string,
  extra: Partial<PastedIngredientLine> = {},
): PastedIngredientLine => ({
  originalText,
  status: 'parsed',
  problem: null,
  quantity: null,
  quantitySpan: null,
  style: null,
  unitCode: null,
  unitSpan: null,
  item: null,
  note: null,
  ...extra,
});

const INGREDIENTS: PastedIngredientList = {
  groups: [
    {
      heading: null,
      headingOriginalText: null,
      headingSpan: null,
      lines: [
        parsed('2 ½ cups flour, sifted', {
          quantity: { kind: 'amount', low: { numerator: 5, denominator: 2 }, high: null },
          quantitySpan: { start: 0, length: 3 },
          style: 'fraction',
          unitCode: 'cup',
          unitSpan: { start: 4, length: 4 },
          item: 'flour',
          note: 'sifted',
        }),
        parsed('1 / 2 cup milk', { status: 'unparsed', problem: 'unreadable-quantity' }),
      ],
    },
    {
      heading: 'For the filling',
      headingOriginalText: 'For the filling:',
      headingSpan: { start: 0, length: 15 },
      lines: [
        parsed('salt to taste', {
          quantity: { kind: 'to-taste', low: null, high: null },
          item: 'salt',
        }),
      ],
    },
  ],
};

const STEPS: PastedStepList = {
  groups: [
    {
      heading: 'Whisk the eggs and milk',
      headingOriginalText: 'Whisk the eggs and milk:',
      headingSpan: { start: 0, length: 23 },
      steps: [
        {
          originalText: '1. Bake.',
          text: 'Bake.',
          textSpan: { start: 3, length: 5 },
          problem: null,
        },
        { originalText: 'Step 2', text: '', textSpan: { start: 6, length: 0 }, problem: 'no-text' },
      ],
    },
  ],
};

describe('the paste review (PP4.14, RCP-003)', () => {
  it('shows what was read in the line’s own words, cut by its spans', () => {
    const line = INGREDIENTS.groups[0].lines[0];
    expect(readAsOf(line)).toEqual([
      { label: 'Amount', text: '2 ½' },
      { label: 'Unit', text: 'cups' },
      { label: 'Ingredient', text: 'flour' },
      { label: 'Note', text: 'sifted' },
    ]);
    expect(readAsOf(INGREDIENTS.groups[1].lines[0])).toEqual([
      { label: 'Amount', text: 'to taste' },
      { label: 'Ingredient', text: 'salt' },
    ]);
    expect(readAsOf(INGREDIENTS.groups[0].lines[1])).toBeNull();
  });

  it('offers every pasted ingredient line, flagging the unread ones, exactly as pasted', () => {
    const review = ingredientReview(INGREDIENTS);
    const items = review.groups.flatMap((g) => g.items);
    expect(items.map((i) => [i.text, i.include])).toEqual([
      ['2 ½ cups flour, sifted', true],
      ['1 / 2 cup milk', true],
      ['salt to taste', true],
    ]);
    expect(items[1].flag).toContain("We couldn't read the amount");
    expect(items[1].flag).toContain(UNREAD_EFFECT);
    expect(chosen(review)).toEqual([
      { heading: null, items: ['2 ½ cups flour, sifted', '1 / 2 cup milk'] },
      { heading: 'For the filling', items: ['salt to taste'] },
    ]);
  });

  it('says a line the save would refuse must be fixed, never that it is kept as written', () => {
    for (const problem of ['too-long', 'ill-formed-text'] as const) {
      expect(ingredientFlag(problem)).toContain("can't be saved as it is");
      expect(ingredientFlag(problem)).not.toContain(UNREAD_EFFECT);
    }
    expect(ingredientFlag('no-item')).toContain(UNREAD_EFFECT);
  });

  it('leaves out what is unticked, and a group with nothing ticked', () => {
    let review = ingredientReview(INGREDIENTS);
    const [first, , salt] = review.groups.flatMap((g) => g.items);
    review = toggleItem(review, first.key, false);
    review = toggleItem(review, salt.key, false);
    expect(chosen(review)).toEqual([{ heading: null, items: ['1 / 2 cup milk'] }]);
    expect(chosenCount(review)).toBe(1);
  });

  it('turns a heading back into a line in its pasted words, joining the group before', () => {
    const review = ingredientReview(INGREDIENTS);
    const turned = toggleHeading(review, review.groups[1].key, true);
    expect(chosen(turned)).toEqual([
      {
        heading: null,
        items: ['2 ½ cups flour, sifted', '1 / 2 cup milk', 'For the filling:', 'salt to taste'],
      },
    ]);
  });

  it('cannot add a step that is only its number, and turns a misread heading into a step', () => {
    const review = stepReview(STEPS);
    const [bake, empty] = review.groups[0].items;
    expect([bake.include, empty.include, empty.addable, empty.label]).toEqual([
      true,
      false,
      false,
      'Step 2',
    ]);
    expect(empty.flag).toContain('only a step number');
    expect(toggleItem(review, empty.key, true)).toEqual(review);
    const turned = toggleHeading(review, review.groups[0].key, true);
    expect(chosen(turned)).toEqual([
      { heading: null, items: ['Whisk the eggs and milk:', 'Bake.'] },
    ]);
  });

  it('says when the paste would not fit the recipe, before a save is refused', () => {
    const review = stepReview(STEPS);
    expect(overLimit(review, { groups: 0, items: 0 })).toBeNull();
    // One step fits beside 99; the step that is only a number is not added.
    expect(overLimit(review, { groups: 1, items: 99 })).toBeNull();
    expect(overLimit(review, { groups: 1, items: 100 })).toBe(
      'A recipe holds up to 100 steps. Adding these would make 101. Leave some out to add the rest.',
    );
    expect(overLimit(review, { groups: 20, items: 0 })).toContain('up to 20 groups of steps');
    // A first group with no heading joins the recipe's last group, so it adds none.
    const headless = toggleHeading(review, review.groups[0].key, true);
    expect(overLimit(headless, { groups: 20, items: 0 })).toBeNull();
  });
});
