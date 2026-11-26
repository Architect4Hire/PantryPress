import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PpToaster } from '@pantrypress/ui';
import axe from 'axe-core';
import { ApiProblem, ApiResult } from '../../core/api/api-problem';
import { RecipeDetail, RecipePreview, RecipesClient } from '../../core/recipes/recipes-client';
import { previewOf, recipeDetail } from './recipe-fixtures.spec-helper';
import {
  PREVIEW_PAUSE_MS,
  readServings,
  RecipePreviewCard,
  SERVINGS_ERROR,
} from './recipe-preview-card';

@Component({
  imports: [RecipePreviewCard],
  template: `<ppa-recipe-preview
    slug="apple-pie"
    [recipe]="recipe()"
    [catchingUp]="catchingUp()"
    (signedOut)="ended.push($event)"
  />`,
})
class Host {
  readonly recipe = signal<RecipeDetail | null>(null);
  readonly catchingUp = signal(false);
  readonly ended: ApiProblem[] = [];
}

const PIE = recipeDetail({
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
          quantity: null,
          quantitySpan: null,
          unitCode: 'cup',
          unitSpan: null,
          item: 'flour',
          note: null,
        },
        {
          id: 'l2',
          originalText: '? a knob of butter',
          status: 'unparsed',
          problem: 'unreadable-quantity',
          quantity: null,
          quantitySpan: null,
          unitCode: null,
          unitSpan: null,
          item: null,
          note: null,
        },
      ],
    },
  ],
  stepGroups: [{ id: 's1', heading: null, steps: [{ id: 'st1', text: 'Bake at 425°F.' }] }],
});

class FakeRecipes {
  readonly made: unknown[][] = [];
  private readonly queue: (ApiResult<RecipePreview> | Promise<ApiResult<RecipePreview>>)[] = [];
  answer(...answers: (ApiResult<RecipePreview> | Promise<ApiResult<RecipePreview>>)[]): void {
    this.queue.push(...answers);
  }
  preview(slug: string, id: string, servings?: number): Promise<ApiResult<RecipePreview>> {
    this.made.push([slug, id, servings]);
    const next = this.queue.shift();
    if (next !== undefined) {
      return Promise.resolve(next);
    }
    return Promise.resolve({ ok: true, status: 200, value: previewOf(PIE, { servings }) });
  }
}

const refused = (status: number, code: string, title: string, errors?: Record<string, string[]>) =>
  ({ ok: false, problem: { status, code, title, ...(errors ? { errors } : {}) } }) as const;

async function mount() {
  const recipes = new FakeRecipes();
  TestBed.configureTestingModule({ providers: [{ provide: RecipesClient, useValue: recipes }] });
  const fixture: ComponentFixture<Host> = TestBed.createComponent(Host);
  const host = fixture.componentInstance;
  const settle = async () => {
    for (let i = 0; i < 3; i += 1) {
      await fixture.whenStable();
      fixture.detectChanges();
    }
  };
  const pause = async () => {
    await vi.advanceTimersByTimeAsync(PREVIEW_PAUSE_MS);
    await settle();
  };
  fixture.detectChanges();
  const root = () => fixture.nativeElement as HTMLElement;
  const text = () => root().textContent?.replace(/\s+/g, ' ').trim() ?? '';
  const lines = () =>
    [...root().querySelectorAll('.line-text')].map((l) => l.textContent?.trim() ?? '');
  const steps = () => [...root().querySelectorAll('.step')].map((s) => s.textContent?.trim() ?? '');
  const radio = (label: string) =>
    [...root().querySelectorAll('label')]
      .find((l) => l.textContent?.trim() === label)
      ?.querySelector('input') as HTMLInputElement | undefined;
  const choose = async (label: string) => {
    const input = radio(label);
    if (!input) {
      throw new Error(`No choice named '${label}'.`);
    }
    input.click();
    await settle();
  };
  const show = async (recipe: RecipeDetail | null) => {
    host.recipe.set(recipe);
    await settle();
    await pause();
  };
  const button = (name: string) =>
    [...root().querySelectorAll<HTMLButtonElement>('button')].find(
      (b) => b.textContent?.trim() === name,
    );
  return {
    recipes,
    fixture,
    host,
    settle,
    pause,
    root,
    text,
    lines,
    steps,
    radio,
    choose,
    show,
    button,
  };
}

describe('the recipe preview (PP4.15)', () => {
  beforeEach(() => vi.useFakeTimers({ shouldAdvanceTime: true }));
  afterEach(() => vi.useRealTimers());

  it('waits for a recipe with a title, and asks for nothing until then', async () => {
    const card = await mount();
    await card.pause();

    expect(card.text()).toContain('The preview appears once your recipe has a title.');
    expect(card.recipes.made).toEqual([]);
  });

  it('shows the saved recipe at 1x as written, with its yield and search issues', async () => {
    const card = await mount();
    card.host.recipe.set(PIE);
    await card.settle();
    expect(card.root().querySelector('pp-progress')).not.toBeNull();

    await card.pause();

    expect(card.recipes.made).toEqual([['apple-pie', PIE.id, undefined]]);
    expect(card.lines()).toEqual(['2 ½ cups flour', '? a knob of butter']);
    expect(card.text()).toContain('Makes 8 servings');
    expect(card.root().querySelector('.flag')).toBeNull();
    expect(card.text()).toContain('Steps stay as you wrote them at every size.');
    // Only the post's issues are left, so the recipe itself is ready.
    expect(card.text()).toContain('This recipe has everything search results ask of it.');
    expect(card.text()).toContain(
      'Add a photo of the finished dish to the post this recipe is published in.',
    );
    expect(card.text()).toContain(
      "The post it's published in gives it an author and a publish date.",
    );
    expect(card.text()).not.toMatch(/JSON|schema/i);
  });

  it('switches size and units at once, from what it was given, and says what it shows', async () => {
    const card = await mount();
    await card.show(PIE);
    const announce = vi.spyOn(TestBed.inject(PpToaster), 'announce');

    await card.choose('Double (2×)');
    expect(card.lines()).toEqual(['[2/1 as-written] 2 ½ cups flour', '? a knob of butter']);
    expect(card.text()).toContain('Makes 16 servings');
    expect(announce).toHaveBeenLastCalledWith('Showing double, As written.');

    await card.choose('Metric grams and °C');
    expect(card.lines()[0]).toBe('[2/1 metric] 2 ½ cups flour');
    expect(card.steps()).toEqual(['[metric] Bake at 425°F.']);
    expect(announce).toHaveBeenLastCalledWith('Showing double, Metric grams and °C.');

    await card.choose('Half (½×)');
    expect(announce).toHaveBeenLastCalledWith('Showing half size, Metric grams and °C.');
    expect(card.recipes.made.length).toBe(1);
  });

  it('says in words why a line is kept as written, tied to the line', async () => {
    const card = await mount();
    await card.show(PIE);
    await card.choose('Triple (3×)');

    const kept = [...card.root().querySelectorAll('.line')][1];
    const flag = kept.querySelector('.flag') as HTMLElement;
    expect(flag.textContent?.trim()).toBe("Kept as you wrote it: we couldn't read this line.");
    expect(kept.getAttribute('aria-describedby')).toBe(flag.id);
  });

  it('offers servings for a whole yield, and asks for the number typed after a pause', async () => {
    const card = await mount();
    await card.show(PIE);
    await card.choose('Servings');
    expect(card.text()).toContain('Enter a number of servings to see the recipe at that size.');

    const box = card.root().querySelector('.servings input') as HTMLInputElement;
    box.value = '12';
    box.dispatchEvent(new Event('input'));
    await card.settle();
    await card.pause();

    expect(card.recipes.made.at(-1)).toEqual(['apple-pie', PIE.id, 12]);
    expect(card.lines()[0]).toBe('[12/8 as-written] 2 ½ cups flour');
    expect(card.text()).toContain('Makes 12 servings');
  });

  it('refuses a number of servings it cannot show without asking, and shows the server’s refusal', async () => {
    const card = await mount();
    await card.show(PIE);
    await card.choose('Servings');
    const box = card.root().querySelector('.servings input') as HTMLInputElement;
    const asked = card.recipes.made.length;

    for (const typed of ['0', '1001', '2.5', 'lots']) {
      box.value = typed;
      box.dispatchEvent(new Event('input'));
      await card.settle();
      await card.pause();
      expect(card.text()).toContain(SERVINGS_ERROR);
    }
    expect(card.recipes.made.length).toBe(asked);

    card.recipes.answer(
      refused(400, 'validation-failed', 'Check the form.', {
        servings: ['Choose 1 to 1,000 servings.'],
      }),
    );
    box.value = '7';
    box.dispatchEvent(new Event('input'));
    await card.settle();
    await card.pause();
    expect(card.text()).toContain('Choose 1 to 1,000 servings.');
  });

  it('offers no servings for a yield that is not one whole number', async () => {
    const card = await mount();
    const loaves = recipeDetail({ yield: null });
    card.recipes.answer({ ok: true, status: 200, value: previewOf(loaves) });
    await card.show(loaves);

    expect(card.radio('Servings')).toBeUndefined();
    expect(card.radio('Triple (3×)')).toBeDefined();
  });

  it('asks again for each new saved version, says it is updating, and drops an older answer', async () => {
    const card = await mount();
    await card.show(PIE);

    let release: (r: ApiResult<RecipePreview>) => void = () => undefined;
    card.recipes.answer(new Promise((resolve) => (release = resolve)));
    card.host.recipe.set({ ...PIE, version: 'v2' });
    await card.settle();
    expect(card.text()).toContain('Updating…');
    await card.pause();

    // A third save lands before the second's preview answers: the second's answer is dropped.
    card.host.recipe.set({ ...PIE, version: 'v3' });
    await card.settle();
    await card.pause();
    release({ ok: true, status: 200, value: { ...previewOf(PIE), version: 'v2', variants: [] } });
    await card.settle();

    expect(card.recipes.made.length).toBe(3);
    expect(card.lines()).toEqual(['2 ½ cups flour', '? a knob of butter']);

    card.host.catchingUp.set(true);
    await card.settle();
    expect(card.text()).toContain('Updating…');
  });

  it('keeps the last preview when an update fails, and tries again on asking', async () => {
    const card = await mount();
    await card.show(PIE);
    card.recipes.answer(refused(0, 'network-error', 'No connection.'));

    await card.show({ ...PIE, version: 'v2' });

    expect(card.text()).toContain('This preview may be out of date');
    expect(card.text()).not.toContain('Updating…');
    expect(card.text()).toContain(
      "We couldn't update the preview. Check your connection and try again.",
    );
    expect(card.lines()).toEqual(['2 ½ cups flour', '? a knob of butter']);

    card.button('Try again')!.click();
    await card.settle();
    expect(card.text()).not.toContain('This preview may be out of date');
  });

  it('says so when it cannot show any preview, and when it has been asked too often', async () => {
    const card = await mount();
    card.recipes.answer(refused(429, 'too-many-requests', 'Too many requests.'));

    await card.show(PIE);

    expect(card.text()).toContain("We couldn't show the preview");
    expect(card.text()).toContain('The preview has been asked for a lot in the last minute.');
    card.button('Try again')!.click();
    await card.settle();
    expect(card.lines()).toEqual(['2 ½ cups flour', '? a knob of butter']);
  });

  it('hands an ended session to the editor', async () => {
    const card = await mount();
    card.recipes.answer(refused(401, 'session-ended', 'Sign in again.'));

    await card.show(PIE);

    expect(card.host.ended.map((p) => p.code)).toEqual(['session-ended']);
  });

  it('lists what the recipe lacks for search, needed first, in plain words', async () => {
    const card = await mount();
    card.recipes.answer({
      ok: true,
      status: 200,
      value: previewOf(PIE, {
        issues: [
          { code: 'image-missing', severity: 'required', from: 'the-post' },
          { code: 'yield-missing-for-nutrition', severity: 'required', from: 'this-recipe' },
          { code: 'description-missing', severity: 'recommended', from: 'this-recipe' },
          { code: 'calories-missing', severity: 'recommended', from: 'this-recipe' },
        ],
      }),
    });

    await card.show(PIE);

    const needed = card.root().querySelector('[aria-labelledby="needed-heading"]');
    const richer = card.root().querySelector('[aria-labelledby="richer-heading"]');
    expect(needed?.textContent).toContain('How much it makes.');
    expect([...(richer?.querySelectorAll('li') ?? [])].map((l) => l.textContent?.trim())).toEqual([
      'A summary that describes the recipe.',
      'Calories per serving, if you know them.',
    ]);
    expect(card.text()).not.toContain('This recipe has everything search results ask of it.');
    expect(card.text()).toContain(
      'Add a photo of the finished dish to the post this recipe is published in.',
    );
  });

  it('empties itself when the recipe is let go', async () => {
    const card = await mount();
    await card.show(PIE);
    await card.show(null);

    expect(card.lines()).toEqual([]);
    expect(card.text()).toContain('The preview appears once your recipe has a title.');
  });

  // ---- From review (design-review, test-gap-analyzer). ----

  it('asks once for a burst of saves, and once for servings typed inside the pause', async () => {
    const card = await mount();
    await card.show(PIE);
    const asked = card.recipes.made.length;

    card.host.recipe.set({ ...PIE, version: 'v2' });
    await card.settle();
    card.host.recipe.set({ ...PIE, version: 'v3' });
    await card.settle();
    await card.pause();
    expect(card.recipes.made.length).toBe(asked + 1);

    await card.choose('Servings');
    const box = card.root().querySelector('.servings input') as HTMLInputElement;
    for (const typed of ['1', '12']) {
      box.value = typed;
      box.dispatchEvent(new Event('input'));
      await card.settle();
    }
    await card.pause();
    expect(card.recipes.made.slice(asked + 1)).toEqual([['apple-pie', PIE.id, 12]]);
  });

  it('goes back to a fixed size, and to servings just shown, without asking', async () => {
    const card = await mount();
    await card.show(PIE);
    await card.choose('Servings');
    const box = card.root().querySelector('.servings input') as HTMLInputElement;
    box.value = '12';
    box.dispatchEvent(new Event('input'));
    await card.settle();
    await card.pause();
    const asked = card.recipes.made.length;

    await card.choose('Original (1×)');
    await card.pause();
    expect(card.lines()[0]).toBe('2 ½ cups flour');
    expect(card.text()).not.toContain('Updating…');
    await card.choose('Servings');
    await card.pause();
    expect(card.lines()[0]).toBe('[12/8 as-written] 2 ½ cups flour');
    expect(card.recipes.made.length).toBe(asked);
  });

  it('announces the servings once they are shown, and asks for a number until then', async () => {
    const card = await mount();
    await card.show(PIE);
    const announce = vi.spyOn(TestBed.inject(PpToaster), 'announce');

    await card.choose('Servings');
    expect(announce).toHaveBeenLastCalledWith('Enter a number of servings.');
    const box = card.root().querySelector('.servings input') as HTMLInputElement;
    box.value = '12';
    box.dispatchEvent(new Event('input'));
    await card.settle();
    await card.pause();
    expect(announce).toHaveBeenLastCalledWith('Showing 12 servings, As written.');
  });

  it('goes back to the original size when the yield stops offering servings', async () => {
    const card = await mount();
    await card.show(PIE);
    await card.choose('Servings');

    const loaves = { ...recipeDetail({ yield: null }), version: 'v2' };
    card.recipes.answer({ ok: true, status: 200, value: previewOf(loaves) });
    await card.show(loaves);

    expect(card.radio('Original (1×)')?.checked).toBe(true);
    expect(card.radio('Servings')).toBeUndefined();
    expect(card.root().querySelector('.servings')).toBeNull();
  });

  it('says why servings were not shown, once, and never as waiting', async () => {
    const card = await mount();
    await card.show(PIE);
    await card.choose('Servings');
    const box = card.root().querySelector('.servings input') as HTMLInputElement;

    card.recipes.answer(
      refused(400, 'validation-failed', 'Check the form.', {
        servings: ['Choose 1 to 1,000 servings.'],
      }),
    );
    box.value = '7';
    box.dispatchEvent(new Event('input'));
    await card.settle();
    await card.pause();
    expect(card.text()).toContain('Choose 1 to 1,000 servings.');
    expect(card.text()).not.toContain('Getting the recipe');

    // A failure for servings alone leaves the recipe's own preview standing, and says what was not shown.
    card.recipes.answer(refused(503, 'unavailable', 'Unavailable.'));
    box.value = '12';
    box.dispatchEvent(new Event('input'));
    await card.settle();
    await card.pause();
    expect(card.text()).toContain("We couldn't show 12 servings");
    expect(card.text()).not.toContain('This preview may be out of date');
    expect(card.text()).not.toContain('Getting the recipe');
    expect(card.text()).not.toContain('Updating…');

    card.button('Try again')!.click();
    await card.settle();
    expect(card.lines()[0]).toBe('[12/8 as-written] 2 ½ cups flour');
  });

  it('never says it is updating once an update has failed, or for a newer save than the editor holds', async () => {
    const card = await mount();
    card.recipes.answer({ ok: true, status: 200, value: { ...previewOf(PIE), version: 'newer' } });
    await card.show(PIE);
    expect(card.text()).not.toContain('Updating…');

    card.recipes.answer(refused(0, 'network-error', 'No connection.'));
    await card.show({ ...PIE, version: 'v2' });
    expect(card.text()).toContain('This preview may be out of date');
    expect(card.text()).not.toContain('Updating…');
  });

  it('shows Try again as busy while it asks', async () => {
    const card = await mount();
    card.recipes.answer(refused(0, 'network-error', 'No connection.'));
    await card.show(PIE);
    let release: (r: ApiResult<RecipePreview>) => void = () => undefined;
    card.recipes.answer(new Promise((resolve) => (release = resolve)));

    card.button('Try again')!.click();
    await card.settle();
    expect(card.button('Try again')!.getAttribute('aria-busy')).toBe('true');
    release({ ok: true, status: 200, value: previewOf(PIE) });
    await card.settle();
    expect(card.lines()[0]).toBe('2 ½ cups flour');
  });

  it("shows the server's words for a recipe that is gone", async () => {
    const card = await mount();
    card.recipes.answer(refused(404, 'recipe-not-found', "We couldn't find that recipe."));

    await card.show(PIE);

    expect(card.text()).toContain("We couldn't find that recipe.");
  });

  it("a different recipe never shows the last one's preview", async () => {
    const card = await mount();
    await card.show(PIE);
    card.recipes.answer(new Promise(() => undefined));

    card.host.recipe.set(recipeDetail({ id: 'another-recipe' }));
    await card.settle();

    expect(card.lines()).toEqual([]);
    expect(card.root().querySelector('pp-progress')).not.toBeNull();
  });

  it('marks a rounded amount and yield, and shows group headings only for more than one group', async () => {
    const card = await mount();
    const two = recipeDetail({
      ingredientGroups: [PIE.ingredientGroups[0], { id: 'g2', heading: 'For the top', lines: [] }],
      stepGroups: [
        { id: 's1', heading: 'Crust', steps: [{ id: 'st1', text: 'Roll.' }] },
        { id: 's2', heading: 'Bake', steps: [{ id: 'st2', text: 'Bake.' }] },
      ],
    });
    const preview = previewOf(two);
    card.recipes.answer({
      ok: true,
      status: 200,
      value: {
        ...preview,
        variants: preview.variants.map((v) => ({
          ...v,
          yield: v.yield && { ...v.yield, isRounded: true },
          ingredientGroups: v.ingredientGroups.map((g) => ({
            ...g,
            lines: g.lines.map((l) => ({ ...l, isRounded: true })),
          })),
        })),
      },
    });
    await card.show(two);
    await card.choose('Metric grams and °C');

    expect(card.root().querySelector('.yield')?.textContent).toContain('(rounded)');
    expect(card.root().querySelectorAll('.line .rounded').length).toBe(2);
    // One ingredient group has lines, but there are two: its heading shows. So do the two step groups'.
    expect(
      [...card.root().querySelectorAll('.group-heading')].map((h) => h.textContent?.trim()),
    ).toEqual(['For the crust', 'Crust', 'Bake']);
  });

  it('says so when there are no ingredients or no steps', async () => {
    const card = await mount();
    const bare = recipeDetail({ ingredientGroups: [], stepGroups: [] });
    card.recipes.answer({ ok: true, status: 200, value: previewOf(bare) });

    await card.show(bare);

    expect(card.text()).toContain('Add ingredients to see them scaled and converted.');
    expect(card.text()).toContain('Add steps to see them here.');
  });

  it('words the post’s part once, asks for its photo, and never lists a video it cannot fix', async () => {
    const card = await mount();
    card.recipes.answer({
      ok: true,
      status: 200,
      value: previewOf(PIE, {
        issues: [
          { code: 'image-missing', severity: 'required', from: 'the-post' },
          { code: 'author-missing', severity: 'recommended', from: 'the-post' },
          { code: 'date-published-missing', severity: 'recommended', from: 'the-post' },
          { code: 'video-not-described', severity: 'recommended', from: 'this-recipe' },
        ],
      }),
    });

    await card.show(PIE);

    expect(card.text()).toContain('This recipe has everything search results ask of it.');
    expect(card.root().querySelector('[aria-labelledby="richer-heading"]')).toBeNull();
    expect(card.text()).toContain(
      'Add a photo of the finished dish to the post this recipe is published in.',
    );
    expect(card.text()).toContain(
      "The post it's published in gives it an author and a publish date.",
    );
    expect(card.text()).toContain(
      "Your video shows on the page. Search results can't show it yet.",
    );
  });

  it('passes axe with flags, servings, and issues showing (contrast is the browser run’s)', async () => {
    const card = await mount();
    await card.show(PIE);
    await card.choose('Servings');
    await card.choose('US cups and °F');
    const results = await axe.run(card.root(), {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(
      results.violations.map(
        (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
      ),
    ).toEqual([]);
  });
});

describe('reading servings', () => {
  it('takes a whole number from 1 to 1,000 and nothing else', () => {
    expect(['1', ' 12 ', '1000'].map(readServings)).toEqual([1, 12, 1000]);
    expect(['', '0', '1001', '2.5', '-3', '1e2', 'twelve', '00000'].map(readServings)).toEqual(
      Array(8).fill(null),
    );
  });
});
