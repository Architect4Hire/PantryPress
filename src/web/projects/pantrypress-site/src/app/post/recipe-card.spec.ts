import { TestBed } from '@angular/core/testing';
import {
  CardIngredientLine,
  CardSteps,
  CardUnits,
  CardVariant,
  Nutrient,
  RecipeCard,
  UnscaledReason,
} from '../page-data/generated/page-data';
import { pageDataExamples } from '../page-data/generated/page-data.examples';
import { PostPage, PageDataDocument } from '../page-data/generated/page-data';
import { CARD_IMAGE_SIZES, RecipeCardView } from './recipe-card';
import {
  DISCLAIMER_CLAIM,
  DISCLAIMER_LABELS,
  DISCLAIMER_NUTRITION,
  NUTRIENT_NAMES,
  UNSCALED_WORDS,
} from './recipe-words';

/*
 * The recipe card (PP7.7, RND-003, RND-004): it shows one precomputed variant and does no arithmetic, pairs the steps it
 * shows with that variant's unit system, and says nothing the blogger did not enter. Its markup as a whole is pinned by
 * the golden files (golden.spec.ts); these are the rules behind what they show.
 */

const example = pageDataExamples.post as PageDataDocument;
const EXAMPLE_CARD = (
  (example.page as PostPage).body.find((s) => s.kind === 'recipe-card') as {
    card: RecipeCard;
  }
).card;

function line(text: string, changes: Partial<CardIngredientLine> = {}): CardIngredientLine {
  return { text, unscaled: null, isRounded: false, isConverted: false, ...changes };
}

function variant(value: string, units: CardUnits, lines: CardIngredientLine[]): CardVariant {
  return {
    factor: { value, text: `${value}×` },
    servings: null,
    units,
    yield: { text: '8 servings', isRounded: false },
    ingredientGroups: [{ heading: null, lines }],
  };
}

function steps(units: CardUnits, texts: string[]): CardSteps {
  return {
    units,
    groups: [{ heading: null, steps: texts.map((text) => ({ text, isConverted: false })) }],
  };
}

const BARE: RecipeCard = {
  anchor: 'recipe-1',
  printHref: '/lemon-tart/print/',
  title: 'Lemon tart',
  summary: null,
  image: null,
  author: null,
  times: { prep: null, cook: null, additional: null, total: null },
  offersServings: false,
  defaultVariant: 0,
  variants: [variant('1', 'as-written', [line('2 cups flour')])],
  steps: [steps('as-written', ['Mix it.'])],
  equipment: [],
  notes: [],
  courses: [],
  cuisines: [],
  diets: [],
  allergens: [],
  nutrition: null,
  video: null,
};

function render(card: RecipeCard, anchor: string | null = 'recipe-1', locale = 'en-US') {
  const fixture = TestBed.createComponent(RecipeCardView);
  fixture.componentRef.setInput('card', card);
  fixture.componentRef.setInput('anchor', anchor);
  fixture.componentRef.setInput('locale', locale);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const texts = (selector: string) =>
    [...element.querySelectorAll(selector)].map((node) =>
      node.textContent?.replace(/\s+/g, ' ').trim(),
    );
  return { element, texts };
}

describe('the recipe card', () => {
  it('shows the one variant page data names as its default, and no other', () => {
    const { texts } = render({
      ...BARE,
      defaultVariant: 1,
      variants: [
        variant('1', 'as-written', [line('2 cups flour')]),
        variant('2', 'as-written', [line('4 cups flour')]),
      ],
    });
    expect(texts('.pps-recipe__lines li')).toEqual(['4 cups flour']);
  });

  it('shows the steps of the shown variant’s own unit system', () => {
    const { texts } = render({
      ...BARE,
      defaultVariant: 1,
      variants: [
        variant('1', 'as-written', [line('2 cups flour')]),
        variant('1', 'metric', [line('250 g flour')]),
      ],
      steps: [steps('as-written', ['Bake at 375°F.']), steps('metric', ['Bake at 190°C.'])],
    });
    expect(texts('.pps-recipe__steps li')).toEqual(['Bake at 190°C.']);
  });

  it('shows no amounts at all when page data names no variant it holds', () => {
    const { element } = render({ ...BARE, defaultVariant: 7 });
    expect(element.querySelectorAll('.pps-recipe__lines li, .pps-recipe__steps li')).toHaveLength(
      0,
    );
    expect(element.querySelector('.pps-recipe__times')).toBeNull();
  });

  it('heads the card with the recipe’s name, which its section is named by', () => {
    const { element } = render(BARE);
    const title = element.querySelector('.pps-recipe__title')!;
    expect(title.tagName).toBe('H2');
    expect(title.id).toBe('recipe-1-title');
    expect(title.textContent).toBe('Lemon tart');
    expect(render(BARE, null).element.querySelector('.pps-recipe__title')!.id).toBe('');
  });

  it('names each part’s heading under the card’s anchor, and none without one', () => {
    const card: RecipeCard = {
      ...BARE,
      equipment: ['Tart pan'],
      notes: ['Keeps three days.'],
      nutrition: {
        servingSize: null,
        facts: [{ nutrient: 'calories', amount: '320', unit: 'kcal' }],
      },
    };
    const withAnchor = render(card);
    expect([...withAnchor.element.querySelectorAll('.pps-recipe__part')].map((h) => h.id)).toEqual([
      'recipe-1-ingredients',
      'recipe-1-steps',
      'recipe-1-equipment',
      'recipe-1-notes',
      'recipe-1-nutrition',
    ]);
    const without = render(card, null);
    expect([...without.element.querySelectorAll('.pps-recipe__part')].map((h) => h.id)).toEqual([
      '',
      '',
      '',
      '',
      '',
    ]);
  });

  it('shows the times row only when there is a time or a yield in it', () => {
    expect(
      render({ ...BARE, variants: [{ ...BARE.variants[0], yield: null }] }).element.querySelector(
        '.pps-recipe__times',
      ),
    ).toBeNull();
    expect(render(BARE).element.querySelector('.pps-recipe__times')).not.toBeNull();
    const { texts } = render({
      ...BARE,
      variants: [{ ...BARE.variants[0], yield: null }],
      times: { prep: { iso: 'PT0M', text: '0 min' }, cook: null, additional: null, total: null },
    });
    // Zero was entered, so it shows (PP4.9).
    expect(texts('.pps-recipe__times dd')).toEqual(['0 min']);
  });

  it('writes each time as the instant a machine reads, beside the words a reader reads', () => {
    const { element } = render(EXAMPLE_CARD);
    expect(
      [...element.querySelectorAll('.pps-recipe__times time')].map((t) =>
        t.getAttribute('datetime'),
      ),
    ).toEqual(['PT30M', 'PT40M', 'PT2H', 'PT3H10M']);
    expect(
      [...element.querySelectorAll('.pps-recipe__times dt')].map((t) => t.textContent),
    ).toEqual(['Prep', 'Cook', 'Chill', 'Total', 'Makes']);
  });

  it('shows a rounded amount and yield as rounded', () => {
    const { texts } = render({
      ...BARE,
      variants: [
        {
          ...variant('2', 'as-written', [
            line('4 cups flour', { isRounded: true }),
            line('a pinch of salt'),
          ]),
          yield: { text: '16 servings', isRounded: true },
        },
      ],
    });
    expect(texts('.pps-recipe__lines li')).toEqual(['4 cups flour (rounded)', 'a pinch of salt']);
    expect(texts('.pps-recipe__times dd')).toContain('16 servings (rounded)');
  });

  it('says a line was not scaled only where the shown variant would have changed it', () => {
    const lines: CardIngredientLine[] = (['unparsed', 'other-amounts'] as UnscaledReason[]).map(
      (unscaled, index) => line(`line ${index}`, { unscaled }),
    );
    // 1× as written: nothing was going to change, so the flag would warn about nothing.
    expect(
      render({ ...BARE, variants: [variant('1', 'as-written', lines)] }).texts(
        '.pps-recipe__lines li',
      ),
    ).toEqual(['line 0', 'line 1']);
    // A size changes amounts; a unit system only writes them again, so a 1× metric card never says "not scaled".
    for (const [changing, change] of [
      [variant('2', 'as-written', lines), 'scaled'],
      [variant('2', 'metric', lines), 'scaled'],
      [variant('1', 'metric', lines), 'converted'],
      [variant('1', 'us', lines), 'converted'],
    ] as const) {
      expect(
        render({
          ...BARE,
          variants: [changing],
          steps: [steps(changing.units, ['Mix it.'])],
        }).texts('.pps-recipe__lines li'),
        change,
      ).toEqual([
        `line 0 ${UNSCALED_WORDS.unparsed[change]}`,
        `line 1 ${UNSCALED_WORDS['other-amounts'][change]}`,
      ]);
    }
  });

  it('falls back to the blogger’s own steps when the shown variant’s set is missing', () => {
    const { texts } = render({
      ...BARE,
      defaultVariant: 0,
      variants: [variant('1', 'metric', [line('250 g flour')])],
      steps: [steps('as-written', ['Bake at 375°F.'])],
    });
    // A recipe with ingredients and no method at all is worse than one whose temperature is in the other system.
    expect(texts('.pps-recipe__steps li')).toEqual(['Bake at 375°F.']);
  });

  it('shows a group’s heading when it has one, and leaves out a group with nothing in it', () => {
    const { texts, element } = render({
      ...BARE,
      variants: [
        {
          ...BARE.variants[0],
          ingredientGroups: [
            { heading: 'Shell', lines: [line('2 cups flour')] },
            { heading: 'Nothing', lines: [] },
            { heading: null, lines: [line('a pinch of salt')] },
          ],
        },
      ],
    });
    expect(texts('.pps-recipe__group')).toEqual(['Shell']);
    expect(element.querySelectorAll('.pps-recipe__lines')).toHaveLength(2);
  });

  it('shows a nutrition panel only when a value was entered, and always with the disclaimer', () => {
    const facts = [
      { nutrient: 'calories' as Nutrient, amount: '320', unit: 'kcal' },
      { nutrient: 'fat' as Nutrient, amount: '14.5', unit: 'g' },
    ];
    // A serving size with no values is no panel (NutritionFacts.HasNutrition).
    const empty = render({ ...BARE, nutrition: { servingSize: '1 slice', facts: [] } });
    expect(empty.element.querySelector('.pps-recipe__nutrition')).toBeNull();
    expect(empty.element.querySelector('.pps-recipe__disclaimer')).toBeNull();

    const shown = render({ ...BARE, nutrition: { servingSize: '1 slice', facts } });
    expect(shown.texts('.pps-recipe__nutrient dt')).toEqual([
      'Serving size',
      NUTRIENT_NAMES.calories,
      NUTRIENT_NAMES.fat,
    ]);
    expect(shown.texts('.pps-recipe__nutrient dd')).toEqual(['1 slice', '320 kcal', '14.5 g']);
    expect(shown.texts('.pps-recipe__disclaimer')).toEqual([
      `${DISCLAIMER_NUTRITION} ${DISCLAIMER_CLAIM}`,
    ]);
  });

  it('shows the disclaimer for a dietary or allergen label even with no nutrition (RND-004)', () => {
    expect(render({ ...BARE, diets: ['Vegetarian'] }).texts('.pps-recipe__disclaimer')).toEqual([
      `${DISCLAIMER_LABELS} ${DISCLAIMER_CLAIM}`,
    ]);
    expect(render({ ...BARE, allergens: ['Eggs'] }).texts('.pps-recipe__disclaimer')).toEqual([
      `${DISCLAIMER_LABELS} ${DISCLAIMER_CLAIM}`,
    ]);
    // A course or a cuisine is no claim about anybody, so it carries no disclaimer of its own.
    expect(
      render({ ...BARE, courses: ['Dessert'] }).element.querySelector('.pps-recipe__disclaimer'),
    ).toBeNull();
    expect(
      render({
        ...BARE,
        diets: ['Vegetarian'],
        nutrition: {
          servingSize: null,
          facts: [{ nutrient: 'calories', amount: '320', unit: 'kcal' }],
        },
      }).texts('.pps-recipe__disclaimer'),
    ).toEqual([`${DISCLAIMER_NUTRITION} ${DISCLAIMER_LABELS} ${DISCLAIMER_CLAIM}`]);
  });

  it('files the recipe only under the words the blogger chose, allergens as "Contains"', () => {
    const { texts } = render(EXAMPLE_CARD);
    expect(texts('.pps-recipe__filed dt')).toEqual(['Course', 'Cuisine', 'Diet', 'Contains']);
    expect(texts('.pps-recipe__filed dd')).toEqual([
      'Dessert',
      'French',
      'Vegetarian',
      'Eggs, Milk, Wheat',
    ]);
    expect(render(BARE).element.querySelector('.pps-recipe__meta')).toBeNull();
  });

  it('gives every list its list role, which taking the markers away would take with them', () => {
    const { element } = render({
      ...EXAMPLE_CARD,
      notes: ['Keeps three days.'],
      equipment: ['Tart pan'],
    });
    const lists = [...element.querySelectorAll('ul, ol')];
    expect(lists.length).toBeGreaterThan(0);
    expect(lists.map((list) => list.getAttribute('role'))).toEqual(lists.map(() => 'list'));
  });

  it('shows no print link for an address that is not this site’s own page', () => {
    for (const printHref of [
      'https://other.example/print/',
      '//other.example/print/',
      'javascript:alert(1)',
      'data:text/html,x',
      '/\\other.example',
      '',
    ]) {
      expect(
        render({ ...BARE, printHref }).element.querySelector('.pps-recipe__actions'),
        printHref,
      ).toBeNull();
    }
    expect(
      render({ ...BARE, printHref: '/lemon-tart/print/' }).element.querySelector(
        '.pps-recipe__actions a',
      ),
    ).not.toBeNull();
  });

  it('shows the photo lazily: the page’s largest paint is the featured image above the body', () => {
    const image = render(EXAMPLE_CARD).element.querySelector('.pps-recipe__photo img')!;
    expect(image.getAttribute('loading')).toBe('lazy');
    expect(image.getAttribute('fetchpriority')).toBeNull();
    expect(image.getAttribute('sizes')).toBe(CARD_IMAGE_SIZES);
    expect(render(BARE).element.querySelector('ppr-image')).toBeNull();
  });

  it('links to the recipe’s print page, and leaves PP12 an empty place for the rating', () => {
    const { element } = render(BARE);
    expect(element.querySelector('.pps-recipe__actions a')?.getAttribute('href')).toBe(
      '/lemon-tart/print/',
    );
    expect(element.querySelector('[data-slot="recipe-rating"]')?.textContent).toBe('');
  });

  it('marks its own English words as English on a site in another language', () => {
    const french = render(EXAMPLE_CARD, 'recipe-1', 'fr-FR').element;
    expect(
      [...french.querySelectorAll('[lang]')].map((node) => node.getAttribute('lang')),
    ).not.toContain(null);
    expect(french.querySelector('.pps-recipe__part')?.getAttribute('lang')).toBe('en');
    // The blogger's own word for an additional time is not PantryPress's English.
    const additional = [...french.querySelectorAll('.pps-recipe__times dt')].find(
      (dt) => dt.textContent === 'Chill',
    )!;
    expect(additional.getAttribute('lang')).toBeNull();
    expect(render(EXAMPLE_CARD).element.querySelector('[lang]')).toBeNull();
  });
});
