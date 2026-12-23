import { DeferBlockState, TestBed } from '@angular/core/testing';
import {
  CardIngredientLine,
  CardSteps,
  CardUnits,
  CardVariant,
  Nutrient,
  RecipeCard,
} from '../page-data/generated/page-data';
import { pageDataExamples } from '../page-data/generated/page-data.examples';
import { PostPage, PageDataDocument } from '../page-data/generated/page-data';
import { CARD_IMAGE_SIZES, RecipeCardView } from './recipe-card';
import {
  DISCLAIMER_CLAIM,
  DISCLAIMER_LABELS,
  DISCLAIMER_NUTRITION,
  NUTRIENT_NAMES,
} from './recipe-words';

/*
 * The recipe card's own parts (PP7.7, RND-004): its head, its foot, the filing and the disclaimer - everything that does
 * not change with a size or a unit system, and so renders inside `@defer (hydrate never)`. What does change is the
 * controls' (`recipe-controls.spec.ts`, PP7.8). The card's markup as a whole is pinned by the golden files
 * (golden.spec.ts); these are the rules behind what they show.
 *
 * The blocks are played through here, because what is being tested is what they hold: on a page they render on the
 * server and are never hydrated.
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

async function render(card: RecipeCard, anchor: string | null = 'recipe-1', locale = 'en-US') {
  const fixture = TestBed.createComponent(RecipeCardView);
  fixture.componentRef.setInput('card', card);
  fixture.componentRef.setInput('anchor', anchor);
  fixture.componentRef.setInput('locale', locale);
  fixture.detectChanges();
  // The card's three blocks, in template order: its head, its controls, and its foot. The two that never hydrate are
  // rendered here, because they are what is being tested; the controls have a spec of their own.
  const blocks = await fixture.getDeferBlocks();
  expect(blocks, 'the head, the controls, and the foot').toHaveLength(3);
  await blocks[0].render(DeferBlockState.Complete);
  await blocks[2].render(DeferBlockState.Complete);
  const element = fixture.nativeElement as HTMLElement;
  const texts = (selector: string) =>
    [...element.querySelectorAll(selector)].map((node) =>
      node.textContent?.replace(/\s+/g, ' ').trim(),
    );
  return { element, texts };
}

describe('the recipe card', () => {
  it('heads the card with the recipe’s name, which its section is named by', async () => {
    const { element } = await render(BARE);
    const title = element.querySelector('.pps-recipe__title')!;
    expect(title.tagName).toBe('H2');
    expect(title.id).toBe('recipe-1-title');
    expect(title.textContent).toBe('Lemon tart');
    expect((await render(BARE, null)).element.querySelector('.pps-recipe__title')!.id).toBe('');
  });

  it('names each part’s heading under the card’s anchor, and none without one', async () => {
    const card: RecipeCard = {
      ...BARE,
      equipment: ['Tart pan'],
      notes: ['Keeps three days.'],
      nutrition: {
        servingSize: null,
        facts: [{ nutrient: 'calories', amount: '320', unit: 'kcal' }],
      },
    };
    const withAnchor = await render(card);
    expect([...withAnchor.element.querySelectorAll('.pps-recipe__part')].map((h) => h.id)).toEqual([
      'recipe-1-equipment',
      'recipe-1-notes',
      'recipe-1-nutrition',
    ]);
    const without = await render(card, null);
    expect([...without.element.querySelectorAll('.pps-recipe__part')].map((h) => h.id)).toEqual([
      '',
      '',
      '',
    ]);
  });

  it('shows a nutrition panel only when a value was entered, and always with the disclaimer', async () => {
    const facts = [
      { nutrient: 'calories' as Nutrient, amount: '320', unit: 'kcal' },
      { nutrient: 'fat' as Nutrient, amount: '14.5', unit: 'g' },
    ];
    // A serving size with no values is no panel (NutritionFacts.HasNutrition).
    const empty = await render({ ...BARE, nutrition: { servingSize: '1 slice', facts: [] } });
    expect(empty.element.querySelector('.pps-recipe__nutrition')).toBeNull();
    expect(empty.element.querySelector('.pps-recipe__disclaimer')).toBeNull();

    const shown = await render({ ...BARE, nutrition: { servingSize: '1 slice', facts } });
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

  it('shows the disclaimer for a dietary or allergen label even with no nutrition (RND-004)', async () => {
    expect(
      (await render({ ...BARE, diets: ['Vegetarian'] })).texts('.pps-recipe__disclaimer'),
    ).toEqual([`${DISCLAIMER_LABELS} ${DISCLAIMER_CLAIM}`]);
    expect(
      (await render({ ...BARE, allergens: ['Eggs'] })).texts('.pps-recipe__disclaimer'),
    ).toEqual([`${DISCLAIMER_LABELS} ${DISCLAIMER_CLAIM}`]);
    // A course or a cuisine is no claim about anybody, so it carries no disclaimer of its own.
    expect(
      (await render({ ...BARE, courses: ['Dessert'] })).element.querySelector(
        '.pps-recipe__disclaimer',
      ),
    ).toBeNull();
    expect(
      (
        await render({
          ...BARE,
          diets: ['Vegetarian'],
          nutrition: {
            servingSize: null,
            facts: [{ nutrient: 'calories', amount: '320', unit: 'kcal' }],
          },
        })
      ).texts('.pps-recipe__disclaimer'),
    ).toEqual([`${DISCLAIMER_NUTRITION} ${DISCLAIMER_LABELS} ${DISCLAIMER_CLAIM}`]);
  });

  it('files the recipe only under the words the blogger chose, allergens as "Contains"', async () => {
    const { texts } = await render(EXAMPLE_CARD);
    expect(texts('.pps-recipe__filed dt')).toEqual(['Course', 'Cuisine', 'Diet', 'Contains']);
    expect(texts('.pps-recipe__filed dd')).toEqual([
      'Dessert',
      'French',
      'Vegetarian',
      'Eggs, Milk, Wheat',
    ]);
    expect((await render(BARE)).element.querySelector('.pps-recipe__meta')).toBeNull();
  });

  it('gives every list its list role, which taking the markers away would take with them', async () => {
    const { element } = await render({
      ...BARE,
      notes: ['Keeps three days.'],
      equipment: ['Tart pan'],
    });
    const lists = [...element.querySelectorAll('ul, ol')];
    expect(lists.length).toBeGreaterThan(0);
    expect(lists.map((list) => list.getAttribute('role'))).toEqual(lists.map(() => 'list'));
  });

  it('shows no print link for an address that is not this site’s own page', async () => {
    for (const printHref of [
      'https://other.example/print/',
      '//other.example/print/',
      'javascript:alert(1)',
      'data:text/html,x',
      '/\\other.example',
      '',
    ]) {
      expect(
        (await render({ ...BARE, printHref })).element.querySelector('.pps-recipe__actions'),
        printHref,
      ).toBeNull();
    }
    expect(
      (await render({ ...BARE, printHref: '/lemon-tart/print/' })).element.querySelector(
        '.pps-recipe__actions a',
      ),
    ).not.toBeNull();
  });

  it('shows the photo lazily: the page’s largest paint is the featured image above the body', async () => {
    const image = (await render(EXAMPLE_CARD)).element.querySelector('.pps-recipe__photo img')!;
    expect(image.getAttribute('loading')).toBe('lazy');
    expect(image.getAttribute('fetchpriority')).toBeNull();
    expect(image.getAttribute('sizes')).toBe(CARD_IMAGE_SIZES);
    expect((await render(BARE)).element.querySelector('ppr-image')).toBeNull();
  });

  it('links to the recipe’s print page, and leaves PP12 an empty place for the rating', async () => {
    const { element } = await render(BARE);
    expect(element.querySelector('.pps-recipe__actions a')?.getAttribute('href')).toBe(
      '/lemon-tart/print/',
    );
    expect(element.querySelector('[data-slot="recipe-rating"]')?.textContent).toBe('');
  });

  it('marks its own English words as English on a site in another language', async () => {
    const french = (await render(EXAMPLE_CARD, 'recipe-1', 'fr-FR')).element;
    expect(
      [...french.querySelectorAll('[lang]')].map((node) => node.getAttribute('lang')),
    ).not.toContain(null);
    expect(french.querySelector('.pps-recipe__part')?.getAttribute('lang')).toBe('en');
    expect((await render(EXAMPLE_CARD)).element.querySelector('[lang]')).toBeNull();
  });
});
