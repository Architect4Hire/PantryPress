import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PpToaster } from '@pantrypress/ui';
import axe from 'axe-core';
import { ApiResult } from '../../core/api/api-problem';
import { DocumentLoad } from '../../core/navigation/document-load';
import { RecipeDrafts } from '../../core/recipes/recipe-drafts';
import {
  RecipeContent,
  RecipeDetail,
  RecipesClient,
  RecipeVocabulary,
} from '../../core/recipes/recipes-client';
import { AccountClient } from '../../core/session/account-client';
import { SessionClient, SessionView } from '../../core/session/session-client';
import { SiteDetail, SitesClient } from '../../core/sites/sites-client';
import dashboardRoutes from '../dashboard/dashboard.routes';
import { SAVE_DELAY_MS } from './recipe-autosave';
import { PREVIEW_PAUSE_MS } from './recipe-preview-card';
import { fieldsFrom } from './recipe-form';
import { echoParts, previewOf, recipeDetail } from './recipe-fixtures.spec-helper';

@Component({ template: '<h1>Sign in</h1>' })
class SignInStandIn {}

const VIEW: SessionView = {
  stage: 'complete',
  accountId: '7f1f5c9a-1d2b-4c3d-9e4f-5a6b7c8d9e0f',
  email: 'cook@example.test',
  emailVerified: true,
  secondFactorVerified: false,
};

const APPLE: SiteDetail = {
  slug: 'apple-pie',
  name: 'Apple Pie Club',
  tagline: '',
  status: 'live',
  role: 'editor',
  host: 'apple-pie.pantrypress.app',
  timeZone: 'America/Chicago',
  reviewRequired: false,
  locale: 'en-US',
  createdAt: '2026-10-01T12:00:00Z',
};

const VOCABULARY: RecipeVocabulary = {
  courses: [
    { code: 'dessert', name: 'Dessert' },
    { code: 'bread', name: 'Bread' },
  ],
  cuisines: [{ code: 'american', name: 'American' }],
  diets: [{ code: 'vegan', name: 'Vegan' }],
  allergens: [{ code: 'milk', name: 'Milk' }],
};

const PIE = recipeDetail();
const EDITOR = `/dashboard/sites/apple-pie/recipes/${PIE.id}`;
const NEW = '/dashboard/sites/apple-pie/recipes/new';

function refused<T>(
  status: number,
  code: string,
  title: string,
  errors?: Record<string, string[]>,
): ApiResult<T> {
  return { ok: false, problem: { status, code, title, ...(errors ? { errors } : {}) } };
}

/** Answers from a queue a test fills; an empty queue answers the fallback. */
class Calls<T> {
  readonly made: unknown[][] = [];
  private readonly queue: T[] = [];
  constructor(private readonly fallback: (args: unknown[]) => T) {}
  answer(...answers: T[]): void {
    this.queue.push(...answers);
  }
  take(args: unknown[]): Promise<T> {
    this.made.push(args);
    return Promise.resolve(this.queue.shift() ?? this.fallback(args));
  }
}

/** The server's answer to a save it took: the recipe as sent, under the next version. */
let versions = 0;
const saved = (content: RecipeContent, id = PIE.id): ApiResult<RecipeDetail> => ({
  ok: true,
  status: 200,
  value: {
    ...PIE,
    ...content,
    id,
    version: `v${++versions}`,
    ...echoParts(content),
  } as RecipeDetail,
});

class FakeRecipes {
  readonly getCalls = new Calls<ApiResult<RecipeDetail>>(() => ({
    ok: true,
    status: 200,
    value: PIE,
  }));
  readonly vocabularyCalls = new Calls<ApiResult<RecipeVocabulary>>(() => ({
    ok: true,
    status: 200,
    value: VOCABULARY,
  }));
  readonly createCalls = new Calls<ApiResult<RecipeDetail>>((args) =>
    saved(args[1] as RecipeContent, 'b0f2c1e4-0000-4000-8000-000000000001'),
  );
  readonly updateCalls = new Calls<ApiResult<RecipeDetail>>((args) =>
    saved(args[3] as RecipeContent),
  );
  readonly restoreCalls = new Calls<ApiResult<void>>(() => ({
    ok: true,
    status: 204,
    value: undefined,
  }));
  get(...args: unknown[]) {
    return this.getCalls.take(args);
  }
  vocabulary(...args: unknown[]) {
    return this.vocabularyCalls.take(args);
  }
  create(...args: unknown[]) {
    return this.createCalls.take(args);
  }
  update(...args: unknown[]) {
    return this.updateCalls.take(args);
  }
  restore(...args: unknown[]) {
    return this.restoreCalls.take(args);
  }
  readonly pasteCalls = new Calls<ApiResult<unknown>>(() => ({
    ok: true,
    status: 200,
    value: { groups: [] },
  }));
  pasteIngredients(...args: unknown[]) {
    return this.pasteCalls.take(['ingredients', ...args]);
  }
  pasteSteps(...args: unknown[]) {
    return this.pasteCalls.take(['steps', ...args]);
  }
  // The preview (PP4.15) of whatever recipe it is asked about, at its own version.
  readonly previewCalls = new Calls<ApiResult<unknown>>(() => ({
    ok: true,
    status: 200,
    value: previewOf(PIE),
  }));
  preview(...args: unknown[]) {
    return this.previewCalls.take(args);
  }
}

class FakeSites {
  get(slug: string): Promise<ApiResult<SiteDetail>> {
    return Promise.resolve(
      slug === APPLE.slug
        ? { ok: true, status: 200, value: APPLE }
        : refused(404, 'site-not-found', 'No site.'),
    );
  }
  list() {
    return Promise.resolve({ ok: true, status: 200, value: { items: [], nextCursor: null } });
  }
}

class FakeSessions {
  readonly session = signal<SessionView | null>(VIEW);
}

async function open(url: string, prepare: (recipes: FakeRecipes) => void = () => undefined) {
  const recipes = new FakeRecipes();
  prepare(recipes);
  TestBed.configureTestingModule({
    providers: [
      { provide: RecipesClient, useValue: recipes },
      { provide: SitesClient, useValue: new FakeSites() },
      { provide: SessionClient, useValue: new FakeSessions() },
      { provide: AccountClient, useValue: {} },
      { provide: DocumentLoad, useValue: { to: () => undefined } },
      provideRouter([
        { path: 'sign-in', component: SignInStandIn },
        { path: 'dashboard', children: dashboardRoutes },
      ]),
    ],
  });
  const harness = await RouterTestingHarness.create();
  const router = TestBed.inject(Router);
  const settle = async () => {
    for (let i = 0; i < 4; i += 1) {
      await harness.fixture.whenStable();
      harness.fixture.detectChanges();
    }
  };
  await router.navigateByUrl(url);
  await settle();
  const root = () => harness.routeNativeElement as HTMLElement;
  const main = () => root().querySelector('main') as HTMLElement;
  const field = (label: string) =>
    [...main().querySelectorAll('pp-field')].find(
      (f) => f.querySelector('label')?.textContent?.replace('(optional)', '').trim() === label,
    ) as HTMLElement | undefined;
  const input = (label: string, within?: string) => {
    const scope = within
      ? [...main().querySelectorAll('fieldset')].find(
          (f) => f.querySelector('legend')?.textContent?.trim() === within,
        )
      : main();
    const match = [...(scope?.querySelectorAll('pp-field') ?? [])].find(
      (f) => f.querySelector('label')?.textContent?.replace('(optional)', '').trim() === label,
    );
    return match?.querySelector('input, textarea') as HTMLInputElement;
  };
  const type = async (control: HTMLInputElement, text: string) => {
    control.value = text;
    control.dispatchEvent(new Event('input'));
    await settle();
  };
  const button = (name: string) => {
    const match = [...main().querySelectorAll<HTMLElement>('button, a')].find(
      (b) => b.textContent?.trim() === name,
    );
    if (!match) {
      throw new Error(`No button named '${name}'.`);
    }
    return match;
  };
  const pause = async () => {
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    await settle();
  };
  return {
    recipes,
    settle,
    root,
    main,
    field,
    input,
    type,
    button,
    pause,
    url: () => router.url,
    h1: () => main().querySelector('h1')?.textContent?.trim(),
    // The words and the detail are two lines, read one after the other.
    status: () => {
      const status = main().querySelector('pp-save-status');
      return status === null
        ? undefined
        : [...status.querySelectorAll('.words, .detail')]
            .map((part) => part.textContent?.trim())
            .join(' ');
    },
    notices: () =>
      [...main().querySelectorAll('pp-notice')].map((n) =>
        n.textContent?.replace(/\s+/g, ' ').trim(),
      ),
    go: async (to: string) => {
      await router.navigateByUrl(to);
      await settle();
    },
  };
}

describe('the recipe editor (PP4.13)', () => {
  beforeEach(() => {
    localStorage.clear();
    vi.useFakeTimers({ shouldAdvanceTime: true });
  });
  afterEach(() => {
    vi.useRealTimers();
    localStorage.clear();
  });

  it('opens a recipe in its details, times, and yield, with the site named', async () => {
    const page = await open(EDITOR);
    expect(page.recipes.getCalls.made[0]).toEqual(['apple-pie', PIE.id]);
    expect(page.h1()).toBe('Apple pie');
    expect(document.title).toBe('Apple pie - Recipes - Apple Pie Club - PantryPress');
    // A closed dialog's heading is not on the page.
    expect(
      [...page.main().querySelectorAll('h2')]
        .filter((h) => h.closest('dialog') === null)
        .map((h) => h.textContent?.trim()),
    ).toEqual([
      'Details',
      'Times',
      'Yield',
      'Ingredients',
      'Steps',
      'Equipment and notes',
      'Nutrition',
      'Preview',
    ]);
    expect(page.input('Title').value).toBe('Apple pie');
    expect(page.input('Title').required).toBe(true);
    expect(page.input('Summary').value).toBe('A deep-dish pie.');
    expect(page.input('Minutes', 'Prep time').value).toBe('30');
    expect([
      page.input('Hours', 'Cook time').value,
      page.input('Minutes', 'Cook time').value,
    ]).toEqual(['1', '15']);
    expect(page.input('Makes').value).toBe('8');
    expect(page.input('Of what').value).toBe('servings');
    expect(page.main().querySelector('.total')?.textContent?.trim()).toBe(
      'Total time: 1 hr 45 min',
    );
    const dessert = [...page.main().querySelectorAll('pp-chip-group label')].find(
      (l) => l.textContent?.trim() === 'Dessert',
    );
    expect(dessert?.querySelector('input')?.checked).toBe(true);
    expect(page.status()).toBe('Saved');
    expect(page.button('All recipes').getAttribute('href')).toBe(
      '/dashboard/sites/apple-pie/recipes',
    );
  });

  // PP4.15: the preview shows the recipe as saved, and is asked for again once each save that moved the version lands.
  it('previews the saved recipe, and again after each save', async () => {
    const page = await open(EDITOR);
    await vi.advanceTimersByTimeAsync(PREVIEW_PAUSE_MS);
    await page.settle();
    expect(page.recipes.previewCalls.made).toEqual([['apple-pie', PIE.id, undefined]]);
    expect(page.main().querySelector('ppa-recipe-preview .line-text')?.textContent?.trim()).toBe(
      '2 ½ cups flour',
    );

    await page.type(page.input('Title'), 'Apple crumble pie');
    await page.pause();
    await vi.advanceTimersByTimeAsync(PREVIEW_PAUSE_MS);
    await page.settle();
    expect(page.recipes.previewCalls.made).toHaveLength(2);
  });

  it('the preview says it is updating while a save is waiting, and stops once it has caught up', async () => {
    const page = await open(EDITOR);
    await vi.advanceTimersByTimeAsync(PREVIEW_PAUSE_MS);
    await page.settle();
    const preview = () => page.main().querySelector('ppa-recipe-preview')?.textContent ?? '';
    expect(preview()).not.toContain('Updating…');

    await page.type(page.input('Title'), 'Apple crumble pie');
    expect(preview()).toContain('Updating…');

    await page.pause();
    await vi.advanceTimersByTimeAsync(PREVIEW_PAUSE_MS);
    await page.settle();
    expect(preview()).not.toContain('Updating…');
  });

  it('a new recipe has no preview until it is made', async () => {
    const page = await open(NEW);
    await vi.advanceTimersByTimeAsync(PREVIEW_PAUSE_MS);
    await page.settle();
    expect(page.recipes.previewCalls.made).toEqual([]);
    expect(page.main().querySelector('ppa-recipe-preview')?.textContent).toContain(
      'The preview appears once your recipe has a title.',
    );
  });

  it('saves a pause in typing, with the version it read and a key, and says so', async () => {
    const page = await open(EDITOR);
    await page.type(page.input('Title'), 'Apple crumble pie');
    expect(page.status()).toBe('Changes not saved yet');
    expect(page.recipes.updateCalls.made).toHaveLength(0);
    await page.pause();
    const [slug, id, version, content, key] = page.recipes.updateCalls.made[0] as [
      string,
      string,
      string,
      RecipeContent,
      string,
    ];
    expect([slug, id, version]).toEqual(['apple-pie', PIE.id, PIE.version]);
    expect(key).toMatch(/^recipe-save-/);
    expect(content.title).toBe('Apple crumble pie');
    // The parts this screen does not edit go back exactly, with their ids.
    expect(content.ingredientGroups).toEqual([
      { id: 'g1', heading: 'For the crust', lines: [{ id: 'l1', originalText: '2 ½ cups flour' }] },
    ]);
    expect(page.status()).toBe('Saved');
    expect(page.h1()).toBe('Apple crumble pie');
  });

  it('keeps what is typed on this device until the server has it', async () => {
    const page = await open(EDITOR, (recipes) =>
      recipes.updateCalls.answer(refused(0, 'unreachable', "We couldn't reach PantryPress.")),
    );
    await page.type(page.input('Summary'), 'Typed offline.');
    const kept = TestBed.inject(RecipeDrafts).read(VIEW.accountId, 'apple-pie', PIE.id);
    expect(kept?.fields['summary']).toBe('Typed offline.');
    await page.pause();
    expect(page.status()).toBe(
      'Not saved yet. Trying again… Your changes are kept on this device.',
    );
  });

  it('shows the additional time’s label only once there is an additional time', async () => {
    const page = await open(EDITOR);
    expect(page.field("What it's for")).toBeUndefined();
    await page.type(page.input('Minutes', 'Additional time'), '45');
    expect(page.field("What it's for")).toBeDefined();
    expect(page.main().querySelector('.total')?.textContent?.trim()).toBe(
      'Total time: 2 hr 30 min',
    );
  });

  it('shows the server’s refusal under the box it is about, and marks the box', async () => {
    const page = await open(EDITOR, (recipes) =>
      recipes.updateCalls.answer(
        refused(400, 'validation-failed', 'Check the recipe.', {
          'content.yield.high': ['Make the high end of the range more than the low end.'],
        }),
      ),
    );
    await page.type(page.input('Up to'), '2');
    await page.pause();
    expect(page.field('Up to')?.textContent).toContain(
      'Make the high end of the range more than the low end.',
    );
    expect(page.input('Up to').getAttribute('aria-invalid')).toBe('true');
    expect(page.status()).toBe("Not saved Fix what's marked below.");
  });

  it('marks a box it cannot read, and sends nothing', async () => {
    const page = await open(EDITOR);
    await page.type(page.input('Makes'), 'eight');
    await page.pause();
    expect(page.recipes.updateCalls.made).toHaveLength(0);
    expect(page.field('Makes')?.textContent).toContain('Enter a number, like 8, 1.5, or 1 1/2.');
  });

  it('offers to keep my changes over a copy changed somewhere else, and does', async () => {
    const page = await open(EDITOR, (recipes) => {
      recipes.updateCalls.answer(refused(409, 'recipe-changed', 'This recipe changed.'));
      recipes.getCalls.answer(
        { ok: true, status: 200, value: PIE },
        {
          ok: true,
          status: 200,
          value: recipeDetail({ version: 'theirs', summary: 'Their summary' }),
        },
      );
    });
    await page.type(page.input('Title'), 'Mine');
    await page.pause();
    expect(page.notices()[0]).toContain('This recipe was changed somewhere else');
    page.button('Keep my changes').click();
    await page.settle();
    await vi.advanceTimersByTimeAsync(0);
    await page.settle();
    const [, , version, content] = page.recipes.updateCalls.made[1] as [
      string,
      string,
      string,
      RecipeContent,
    ];
    expect(version).toBe('theirs');
    expect(content.title).toBe('Mine');
    expect(content.summary).toBe('Their summary');
    expect(page.input('Summary').value).toBe('Their summary');
  });

  it('shows a recipe the caller may not change, with nothing to type in', async () => {
    const page = await open(EDITOR, (recipes) =>
      recipes.getCalls.answer({ ok: true, status: 200, value: recipeDetail({ canEdit: false }) }),
    );
    expect(page.notices()[0]).toContain('You can view this recipe');
    // Read-only, not disabled: every word can still be reached, read in full, and copied.
    expect(page.input('Title').readOnly).toBe(true);
    expect(page.input('Title').disabled).toBe(false);
    expect(page.input('Minutes', 'Prep time').readOnly).toBe(true);
    expect(page.input('Summary').readOnly).toBe(true);
    // The chips have no read-only state, so they alone are disabled.
    expect(page.main().querySelector<HTMLInputElement>('pp-chip-group input')?.disabled).toBe(true);
    expect(page.main().querySelector('pp-save-status')).toBeNull();
  });

  it('offers to restore an archived recipe, and then it can be edited', async () => {
    const page = await open(EDITOR, (recipes) =>
      recipes.getCalls.answer(
        { ok: true, status: 200, value: recipeDetail({ archivedAt: '2026-11-14T19:00:00Z' }) },
        { ok: true, status: 200, value: recipeDetail({ version: 'restored' }) },
      ),
    );
    expect(page.notices()[0]).toContain('This recipe is archived');
    expect(page.input('Title').readOnly).toBe(true);
    page.button('Restore').click();
    await page.settle();
    expect(page.recipes.restoreCalls.made[0]?.slice(0, 2)).toEqual(['apple-pie', PIE.id]);
    expect(page.input('Title').readOnly).toBe(false);
    expect(page.notices()).toEqual([]);
  });

  it.each(['recipe-not-found', 'not-found'])('says a recipe is not there for %s', async (code) => {
    const page = await open(EDITOR, (recipes) =>
      recipes.getCalls.answer(refused(404, code, 'Not found.')),
    );
    expect(page.main().querySelector('pp-empty-state')?.textContent).toContain(
      "We couldn't find that recipe",
    );
    expect(page.button('Go to your recipes').getAttribute('href')).toBe(
      '/dashboard/sites/apple-pie/recipes',
    );
  });

  it('says when the recipe could not be loaded, and tries again', async () => {
    const page = await open(EDITOR, (recipes) =>
      recipes.getCalls.answer(refused(503, 'unexpected-error', 'Something went wrong.')),
    );
    expect(page.notices()[0]).toContain("The recipe couldn't be loaded");
    page.button('Try again').click();
    await page.settle();
    expect(page.input('Title').value).toBe('Apple pie');
  });

  it('goes to sign in when the session has ended', async () => {
    const page = await open(EDITOR, (recipes) =>
      recipes.getCalls.answer(refused(401, 'session-ended', 'Signed out.')),
    );
    expect(page.url()).toMatch(/^\/sign-in\?/);
  });

  it('keeps every choice when the words cannot be loaded, and offers to try again', async () => {
    const page = await open(EDITOR, (recipes) =>
      recipes.vocabularyCalls.answer(refused(503, 'unexpected-error', 'Down.')),
    );
    expect(page.main().querySelector('pp-chip-group')).toBeNull();
    expect(page.notices()[0]).toContain("can't be shown right now");
    await page.type(page.input('Title'), 'Still saves');
    await page.pause();
    const content = page.recipes.updateCalls.made[0][3] as RecipeContent;
    expect(content.courses).toEqual(['dessert']);
    page.button('Try again').click();
    await page.settle();
    expect(page.main().querySelectorAll('pp-chip-group').length).toBeGreaterThan(0);
  });

  it('keeps More details open while its error goes away under the person typing', async () => {
    const page = await open(EDITOR, (recipes) =>
      recipes.updateCalls.answer(
        refused(400, 'validation-failed', 'Check the recipe.', {
          'content.videoUrl': [
            'Use the address of a video on YouTube or Vimeo, starting https://.',
          ],
        }),
      ),
    );
    const details = page.main().querySelector('details')!;
    expect(details.open).toBe(false);
    await page.type(page.input('Video'), 'https://example.com/v');
    await page.pause();
    expect(details.open).toBe(true);
    expect(page.input('Video').getAttribute('aria-invalid')).toBe('true');
    const video = page.input('Video');
    video.focus();
    await page.type(video, 'https://youtu.be/abc');
    await page.pause();
    expect(page.field('Video')?.querySelector('pp-field-error')).toBeNull();
    expect(details.open).toBe(true);
    expect(document.activeElement).toBe(page.input('Video'));
  });

  it('says a time it cannot read once, from either of its boxes', async () => {
    const page = await open(EDITOR);
    await page.type(page.input('Hours', 'Cook time'), 'one');
    await page.pause();
    const set = [...page.main().querySelectorAll('pp-fieldset')].find(
      (f) => f.querySelector('legend')?.textContent?.trim() === 'Cook time',
    )!;
    const errors = set.querySelectorAll('pp-field-error');
    expect(errors).toHaveLength(1);
    for (const box of set.querySelectorAll('input')) {
      expect(box.getAttribute('aria-invalid')).toBe('true');
      expect(box.getAttribute('aria-describedby')?.split(' ')).toContain(errors[0].id);
    }
    expect(page.input('Hours', 'Cook time').getAttribute('aria-label')).toBe('Cook time, hours');
  });

  it('puts a refused course under the course chips, inside their group', async () => {
    const page = await open(EDITOR, (recipes) =>
      recipes.updateCalls.answer(
        refused(400, 'validation-failed', 'Check the recipe.', {
          'content.courses': ['Choose up to 5 courses.'],
        }),
      ),
    );
    await page.type(page.input('Title'), 'Many courses');
    await page.pause();
    const course = page.main().querySelector('pp-chip-group fieldset')!;
    expect(course.querySelector('pp-field-error')?.textContent).toContain(
      'Choose up to 5 courses.',
    );
    expect(course.getAttribute('aria-invalid')).toBe('true');
  });

  it('offers to undo setting my changes aside for the newer copy', async () => {
    const page = await open(EDITOR, (recipes) => {
      recipes.updateCalls.answer(refused(409, 'recipe-changed', 'This recipe changed.'));
      recipes.getCalls.answer(
        { ok: true, status: 200, value: PIE },
        { ok: true, status: 200, value: recipeDetail({ version: 'theirs', title: 'Their title' }) },
      );
    });
    const show = vi.spyOn(TestBed.inject(PpToaster), 'show');
    await page.type(page.input('Title'), 'Mine');
    await page.pause();
    page.button('Use the newer copy').click();
    await page.settle();
    expect(page.input('Title').value).toBe('Their title');
    const toast = show.mock.calls.at(-1)![0];
    expect(toast.action?.label).toBe('Undo');
    toast.action!.run();
    await page.settle();
    expect(page.input('Title').value).toBe('Mine');
    expect(page.notices()[0]).toContain('This recipe was changed somewhere else');
  });

  describe('a new recipe', () => {
    it('makes the recipe once it has a title, gives it its address, and keeps focus where the person types', async () => {
      const page = await open(NEW);
      expect(page.h1()).toBe('New recipe');
      expect(page.field('Title')?.textContent).toContain(
        'Your recipe is saved as soon as it has a title.',
      );
      expect(page.main().querySelector('pp-save-status')).toBeNull();

      await page.type(page.input('Summary'), 'Before a title');
      await page.pause();
      expect(page.recipes.createCalls.made).toHaveLength(0);

      const title = page.input('Title');
      title.focus();
      await page.type(title, 'Plum tart');
      await page.pause();
      expect(page.recipes.createCalls.made).toHaveLength(1);
      const [slug, content] = page.recipes.createCalls.made[0] as [string, RecipeContent];
      expect(slug).toBe('apple-pie');
      expect(content).toMatchObject({ title: 'Plum tart', summary: 'Before a title' });
      expect(page.url()).toBe(
        '/dashboard/sites/apple-pie/recipes/b0f2c1e4-0000-4000-8000-000000000001',
      );
      expect(document.activeElement).toBe(page.input('Title'));
      expect(page.h1()).toBe('Plum tart');
      // The same screen goes on: the next pause is an update, never another create or a reload.
      expect(page.recipes.getCalls.made).toHaveLength(0);
      await page.type(page.input('Title'), 'Plum tart, rustic');
      await page.pause();
      expect(page.recipes.createCalls.made).toHaveLength(1);
      expect(page.recipes.updateCalls.made).toHaveLength(1);
    });

    it('picks up a new recipe started here before, and can start a blank one instead', async () => {
      // Left by an earlier visit, under this account and site.
      localStorage.setItem(
        `pp-recipe-draft:${VIEW.accountId}:apple-pie:new`,
        JSON.stringify({
          recipeId: null,
          baseVersion: null,
          fields: { ...fieldsFrom(PIE), title: '', summary: 'Started earlier' },
          edited: ['summary'],
          outstanding: null,
        }),
      );
      const page = await open(NEW);
      expect(page.notices()[0]).toContain('We kept the recipe you started');
      expect(page.input('Summary').value).toBe('Started earlier');
      page.button('Start a blank recipe').click();
      await page.settle();
      expect(page.input('Summary').value).toBe('');
      expect(TestBed.inject(RecipeDrafts).read(VIEW.accountId, 'apple-pie', null)).toBeNull();
    });
  });

  it('passes axe on a recipe and on a new one (contrast is the browser run’s)', async () => {
    for (const url of [EDITOR, NEW]) {
      TestBed.resetTestingModule();
      const page = await open(url);
      page.main().querySelector('details')?.setAttribute('open', '');
      const results = await axe.run(page.root(), {
        runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
        rules: { 'color-contrast': { enabled: false } },
      });
      expect(
        results.violations.map(
          (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
        ),
      ).toEqual([]);
    }
  }, 30_000);
});

/** jsdom has no `showModal()`: opened and closed as a browser does, for these specs only. */
function installDialogStandIn(): () => void {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const had = { showModal: proto['showModal'], close: proto['close'] };
  proto['showModal'] = function (this: HTMLDialogElement) {
    this.setAttribute('open', '');
  };
  proto['close'] = function (this: HTMLDialogElement) {
    if (this.hasAttribute('open')) {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    }
  };
  return () => {
    proto['showModal'] = had.showModal;
    proto['close'] = had.close;
  };
}

const UNREAD_LINE = {
  id: 'l2',
  originalText: '1 / 2 cup milk',
  status: 'unparsed' as const,
  problem: 'ambiguous-quantity' as const,
  quantity: null,
  quantitySpan: null,
  unitCode: null,
  unitSpan: null,
  item: null,
  note: null,
};

/** The pie with one line the server could not read, in one group with no heading. */
const UNREAD = recipeDetail({
  ingredientGroups: [
    { id: 'g1', heading: null, lines: [PIE.ingredientGroups[0].lines[0], UNREAD_LINE] },
  ],
});

describe('the recipe editor’s ingredients and steps (PP4.14)', () => {
  let restoreDialogs: () => void;
  beforeEach(() => {
    localStorage.clear();
    vi.useFakeTimers({ shouldAdvanceTime: true });
    restoreDialogs = installDialogStandIn();
  });
  afterEach(() => {
    restoreDialogs();
    vi.useRealTimers();
    localStorage.clear();
  });

  const box = (root: HTMLElement, name: string) =>
    root.querySelector(`[aria-label="${name}"]`) as HTMLInputElement | null;
  const press = (target: Element, key: string, init: KeyboardEventInit = {}) =>
    target.dispatchEvent(
      new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...init }),
    );
  const spoken = () => TestBed.inject(PpToaster).announcements().at(-1)?.text;
  const card = (root: HTMLElement, heading: string) =>
    [...root.querySelectorAll('ppa-recipe-parts')].find(
      (c) => c.querySelector('h2')?.textContent?.trim() === heading,
    ) as HTMLElement;
  const lastSave = (recipes: FakeRecipes) =>
    recipes.updateCalls.made.at(-1)?.[3] as RecipeContent | undefined;
  const withUnread = (recipes: FakeRecipes) =>
    recipes.getCalls.answer({ ok: true, status: 200, value: UNREAD });

  it('shows each line in its own box, and flags a line the server could not read, kept as written', async () => {
    const page = await open(EDITOR, withUnread);
    const ingredients = card(page.main(), 'Ingredients');
    expect(box(ingredients, 'Ingredient 1')?.value).toBe('2 ½ cups flour');
    const milk = box(ingredients, 'Ingredient 2')!;
    expect(milk.value).toBe('1 / 2 cup milk');
    const flag = page.root().querySelector(`#${milk.getAttribute('aria-describedby')}`);
    expect(flag?.textContent).toContain('The amount could be read more than one way.');
    expect(flag?.textContent).toContain('kept exactly as you wrote it');
    expect(milk.getAttribute('aria-invalid')).toBeNull();
    expect(ingredients.textContent).toContain("1 line couldn't be read.");
    // Edited, it is read again when saved; until then it is not flagged.
    await page.type(milk, '½ cup milk');
    expect(box(ingredients, 'Ingredient 2')?.getAttribute('aria-describedby')).toBeNull();
  });

  it('moves a line with Alt and an arrow, keeping focus on it and saying where it went', async () => {
    const page = await open(EDITOR, withUnread);
    const ingredients = card(page.main(), 'Ingredients');
    const milk = box(ingredients, 'Ingredient 2')!;
    milk.focus();
    press(milk, 'ArrowUp', { altKey: true });
    await page.settle();
    expect(box(ingredients, 'Ingredient 1')?.value).toBe('1 / 2 cup milk');
    expect(document.activeElement).toBe(box(ingredients, 'Ingredient 1'));
    expect(spoken()).toBe('Moved. Now ingredient 1.');
    await page.pause();
    expect(lastSave(page.recipes)?.ingredientGroups[0].lines).toEqual([
      { id: 'l2', originalText: '1 / 2 cup milk' },
      { id: 'l1', originalText: '2 ½ cups flour' },
    ]);
  });

  it('moves by buttons too, which stop at the ends and keep focus where it can be', async () => {
    const page = await open(EDITOR, withUnread);
    const ingredients = card(page.main(), 'Ingredients');
    const named = (label: string) =>
      ingredients.querySelector(`button[aria-label="${label}"]`) as HTMLButtonElement;
    expect(named('Move ingredient 1 up').disabled).toBe(true);
    expect(named('Move ingredient 2 down').disabled).toBe(true);
    named('Move ingredient 1 down').click();
    await page.settle();
    expect(box(ingredients, 'Ingredient 2')?.value).toBe('2 ½ cups flour');
    // It reached the end its button points to, so focus went to the other way.
    expect(document.activeElement?.getAttribute('aria-label')).toBe('Move ingredient 2 up');
  });

  it('starts a new line with Enter, and gives it the id its save got', async () => {
    const page = await open(EDITOR);
    const ingredients = card(page.main(), 'Ingredients');
    press(box(ingredients, 'Ingredient 1')!, 'Enter');
    await page.settle();
    const egg = box(ingredients, 'Ingredient 2')!;
    expect(document.activeElement).toBe(egg);
    await page.type(egg, '1 egg');
    await page.pause();
    expect(lastSave(page.recipes)?.ingredientGroups[0].lines[1]).toEqual({
      id: null,
      originalText: '1 egg',
    });
    await page.type(box(ingredients, 'Ingredient 2')!, '1 large egg');
    await page.pause();
    expect(lastSave(page.recipes)?.ingredientGroups[0].lines[1].id).toMatch(/^l-/);
    expect(page.recipes.updateCalls.made).toHaveLength(2);
    expect(page.status()).toBe('Saved');
  });

  it('flags a new line the server could not read once it is saved', async () => {
    const page = await open(EDITOR);
    const ingredients = card(page.main(), 'Ingredients');
    page.button('Add an ingredient').click();
    await page.settle();
    // The stand-in server cannot read a line starting with a question mark.
    await page.type(box(ingredients, 'Ingredient 2')!, '? a pinch of something');
    await page.pause();
    expect(ingredients.textContent).toContain("We couldn't read the amount in this line.");
  });

  it('removes a line with words in it only with an undo, and puts it back where it was', async () => {
    const page = await open(EDITOR, withUnread);
    const ingredients = card(page.main(), 'Ingredients');
    (ingredients.querySelector('button[aria-label="Remove ingredient 1"]') as HTMLElement).click();
    await page.settle();
    expect(box(ingredients, 'Ingredient 1')?.value).toBe('1 / 2 cup milk');
    expect(document.activeElement).toBe(box(ingredients, 'Ingredient 1'));
    const toast = TestBed.inject(PpToaster).toasts().at(-1)!;
    expect(toast.message).toBe('Ingredient 1 removed.');
    toast.action!.run();
    await page.settle();
    expect(box(ingredients, 'Ingredient 1')?.value).toBe('2 ½ cups flour');
    expect(box(ingredients, 'Ingredient 2')?.value).toBe('1 / 2 cup milk');
  });

  it('shows the server’s error on the line it is about', async () => {
    const page = await open(EDITOR, (r) =>
      r.updateCalls.answer(
        refused(400, 'validation-failed', 'Check the recipe.', {
          'content.ingredientGroups[0].lines[0].originalText': ['Keep this to 500 characters.'],
        }),
      ),
    );
    const ingredients = card(page.main(), 'Ingredients');
    await page.type(box(ingredients, 'Ingredient 1')!, '2 ½ cups flour, sifted');
    await page.pause();
    const flour = box(ingredients, 'Ingredient 1')!;
    expect(flour.getAttribute('aria-invalid')).toBe('true');
    const message = page.root().querySelector(`#${flour.getAttribute('aria-describedby')}`);
    expect(message?.textContent).toContain('Keep this to 500 characters.');
    expect(page.notices().join(' ')).not.toContain('Something else in this recipe needs fixing');
  });

  it('pastes a list, shows what was read for review, and adds what is ticked', async () => {
    const page = await open(EDITOR);
    page.recipes.pasteCalls.answer({
      ok: true,
      status: 200,
      value: {
        groups: [
          {
            heading: 'For the filling',
            headingOriginalText: 'For the filling:',
            headingSpan: { start: 0, length: 15 },
            lines: [
              {
                originalText: '6 apples, sliced',
                status: 'parsed',
                problem: null,
                quantity: { kind: 'amount', low: { numerator: 6, denominator: 1 }, high: null },
                quantitySpan: { start: 0, length: 1 },
                style: 'fraction',
                unitCode: null,
                unitSpan: null,
                item: 'apples',
                note: 'sliced',
              },
              { ...UNREAD_LINE, style: null },
              { ...UNREAD_LINE, originalText: 'a typo line', style: null },
            ],
          },
        ],
      },
    });
    const ingredients = card(page.main(), 'Ingredients');
    page.button('Paste a list').click();
    await page.settle();
    const dialog = ingredients.querySelector('dialog')!;
    expect(dialog.hasAttribute('open')).toBe(true);
    const pasted = 'For the filling:\n6 apples, sliced\n1 / 2 cup milk\na typo line';
    await page.type(dialog.querySelector<HTMLInputElement>('textarea')!, pasted);
    page.button('Read the list').click();
    await page.settle();
    expect(page.recipes.pasteCalls.made[0]).toEqual(['ingredients', 'apple-pie', pasted]);
    expect(document.activeElement?.textContent?.trim()).toBe('Check what we read');
    expect(dialog.textContent).toContain('We found 3 ingredients under 1 heading.');
    // Read as one sentence, the parts apart.
    expect(dialog.querySelector('.read-as')?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Read as: Amount 6, Ingredient apples, Note sliced',
    );
    const ticks = [...dialog.querySelectorAll<HTMLInputElement>('.review-item input')];
    ticks[2].click();
    await page.settle();
    page.button('Add 2 ingredients').click();
    await page.settle();
    expect(dialog.hasAttribute('open')).toBe(false);
    expect(box(ingredients, 'Ingredient 1 in For the filling')?.value).toBe('6 apples, sliced');
    expect(box(ingredients, 'Ingredient 2 in For the filling')?.value).toBe('1 / 2 cup milk');
    await page.pause();
    expect(lastSave(page.recipes)?.ingredientGroups).toEqual([
      { id: 'g1', heading: 'For the crust', lines: [{ id: 'l1', originalText: '2 ½ cups flour' }] },
      {
        id: null,
        heading: 'For the filling',
        lines: [
          { id: null, originalText: '6 apples, sliced' },
          { id: null, originalText: '1 / 2 cup milk' },
        ],
      },
    ]);
    const toast = TestBed.inject(PpToaster).toasts().at(-1)!;
    expect(toast.message).toBe('Added 2 ingredients.');
    toast.action!.run();
    await page.settle();
    expect(box(ingredients, 'Ingredient 1 in For the filling')).toBeNull();
    expect(box(ingredients, 'Ingredient 1')?.value).toBe('2 ½ cups flour');
  });

  it('says why a paste was refused, in the API’s words at the box or in plain words', async () => {
    const page = await open(EDITOR);
    page.recipes.pasteCalls.answer(
      refused(400, 'validation-failed', 'Check the list.', { text: ['Paste at most 200 lines.'] }),
      refused(429, 'rate-limited', 'Slow down.'),
    );
    const steps = card(page.main(), 'Steps');
    (steps.querySelector('.top button') as HTMLElement).click();
    await page.settle();
    const dialog = steps.querySelector('dialog')!;
    // The Steps card's own dialog: the Ingredients card has one too.
    const read = () => dialog.querySelector<HTMLElement>('.actions button:last-child')!;
    await page.type(dialog.querySelector<HTMLInputElement>('textarea')!, 'Bake.');
    read().click();
    await page.settle();
    expect(dialog.querySelector('pp-field')?.textContent).toContain('Paste at most 200 lines.');
    read().click();
    await page.settle();
    expect(dialog.querySelector('pp-notice')?.textContent).toContain("You've pasted a lot");
    expect(page.recipes.pasteCalls.made.map((c) => c[0])).toEqual(['steps', 'steps']);
  });

  it('shows a recipe the caller may only read with nothing to move, remove, add, or paste', async () => {
    const page = await open(EDITOR, (r) =>
      r.getCalls.answer({ ok: true, status: 200, value: { ...UNREAD, canEdit: false } }),
    );
    const ingredients = card(page.main(), 'Ingredients');
    expect(ingredients.querySelectorAll('button')).toHaveLength(0);
    expect(box(ingredients, 'Ingredient 1')?.readOnly).toBe(true);
    // The flag still says what the server could not read.
    expect(ingredients.textContent).toContain("1 line couldn't be read.");
  });

  it('puts focus on the first line pasted into an empty list, once the dialog has closed', async () => {
    const page = await open(NEW);
    page.recipes.pasteCalls.answer({
      ok: true,
      status: 200,
      value: {
        groups: [
          {
            heading: null,
            headingOriginalText: null,
            headingSpan: null,
            steps: [
              {
                originalText: 'Bake.',
                text: 'Bake.',
                textSpan: { start: 0, length: 5 },
                problem: null,
              },
            ],
          },
        ],
      },
    });
    const steps = card(page.main(), 'Steps');
    [...steps.querySelectorAll<HTMLElement>('.empty button')]
      .find((b) => b.textContent?.trim() === 'Paste a list')!
      .click();
    await page.settle();
    const dialog = steps.querySelector('dialog')!;
    await page.type(dialog.querySelector<HTMLInputElement>('textarea')!, 'Bake.');
    dialog.querySelector<HTMLElement>('.actions button:last-child')!.click();
    await page.settle();
    dialog.querySelector<HTMLElement>('.actions button:last-child')!.click();
    await page.settle();
    await vi.advanceTimersByTimeAsync(1);
    expect(document.activeElement).toBe(box(steps, 'Step 1'));
  });

  it('names each heading it offers to turn into a line, and turns it back in its pasted words', async () => {
    const page = await open(EDITOR);
    page.recipes.pasteCalls.answer({
      ok: true,
      status: 200,
      value: {
        groups: [
          {
            heading: 'Whisk the eggs',
            headingOriginalText: 'Whisk the eggs:',
            headingSpan: { start: 0, length: 14 },
            steps: [
              {
                originalText: 'Bake.',
                text: 'Bake.',
                textSpan: { start: 0, length: 5 },
                problem: null,
              },
            ],
          },
        ],
      },
    });
    const steps = card(page.main(), 'Steps');
    (steps.querySelector('.top button') as HTMLElement).click();
    await page.settle();
    const dialog = steps.querySelector('dialog')!;
    await page.type(dialog.querySelector<HTMLInputElement>('textarea')!, 'Whisk the eggs:\nBake.');
    dialog.querySelector<HTMLElement>('.actions button:last-child')!.click();
    await page.settle();
    const toggle = [...dialog.querySelectorAll('pp-checkbox')].find((c) =>
      c.textContent?.includes('not a heading'),
    )!;
    expect(toggle.textContent?.trim()).toBe('“Whisk the eggs:” is a step, not a heading');
    toggle.querySelector('input')!.click();
    await page.settle();
    dialog.querySelector<HTMLElement>('.actions button:last-child')!.click();
    await page.settle();
    expect(box(steps, 'Step 2')?.value).toBe('Whisk the eggs:');
    expect(box(steps, 'Step 3')?.value).toBe('Bake.');
  });

  it('says plainly when a list cannot be read right now, and typing still works', async () => {
    const page = await open(EDITOR);
    page.recipes.pasteCalls.answer(refused(503, 'unavailable', 'Service unavailable.'));
    const ingredients = card(page.main(), 'Ingredients');
    (ingredients.querySelector('.top button') as HTMLElement).click();
    await page.settle();
    const dialog = ingredients.querySelector('dialog')!;
    await page.type(dialog.querySelector<HTMLInputElement>('textarea')!, '1 egg');
    dialog.querySelector<HTMLElement>('.actions button:last-child')!.click();
    await page.settle();
    expect(dialog.querySelector('pp-notice')?.textContent).toContain(
      "We couldn't read the list right now.",
    );
  });

  it('shows the empty list again once every line is removed', async () => {
    const page = await open(EDITOR);
    const steps = card(page.main(), 'Steps');
    (steps.querySelector('button[aria-label="Remove step 1"]') as HTMLElement).click();
    await page.settle();
    expect(steps.textContent).toContain('No steps yet.');
    [...steps.querySelectorAll<HTMLElement>('.empty button')]
      .find((b) => b.textContent?.trim() === 'Add a step')!
      .click();
    await page.settle();
    expect(document.activeElement).toBe(box(steps, 'Step 1'));
  });

  it('starts an empty list with one obvious action, which puts focus in the first box', async () => {
    const page = await open(NEW);
    const steps = card(page.main(), 'Steps');
    expect(steps.textContent).toContain('No steps yet.');
    const add = [...steps.querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === 'Add a step',
    )!;
    add.click();
    await page.settle();
    expect(document.activeElement).toBe(box(steps, 'Step 1'));
  });

  it('passes axe with a flag, an error, more than one group, and the review open', async () => {
    const page = await open(EDITOR, (r) => {
      r.getCalls.answer({
        ok: true,
        status: 200,
        value: {
          ...UNREAD,
          ingredientGroups: [
            ...UNREAD.ingredientGroups,
            { id: 'g2', heading: 'To serve', lines: [] },
          ],
        },
      });
      r.updateCalls.answer(
        refused(400, 'validation-failed', 'Check the recipe.', {
          'content.stepGroups[0].steps[0].text': ['Keep this to 2,000 characters.'],
        }),
      );
    });
    const steps = card(page.main(), 'Steps');
    await page.type(box(steps, 'Step 1')!, 'Make the crust, then chill it.');
    await page.pause();
    expect(steps.textContent).toContain('Keep this to 2,000 characters.');
    page.recipes.pasteCalls.answer({
      ok: true,
      status: 200,
      value: {
        groups: [
          {
            heading: null,
            headingOriginalText: null,
            headingSpan: null,
            steps: [
              {
                originalText: '1. Bake.',
                text: 'Bake.',
                textSpan: { start: 3, length: 5 },
                problem: null,
              },
              {
                originalText: 'Step 2',
                text: '',
                textSpan: { start: 6, length: 0 },
                problem: 'no-text',
              },
            ],
          },
        ],
      },
    });
    (steps.querySelector('.top button') as HTMLElement).click();
    await page.settle();
    await page.type(steps.querySelector<HTMLInputElement>('dialog textarea')!, '1. Bake.\nStep 2');
    steps.querySelector<HTMLElement>('dialog .actions button:last-child')!.click();
    await page.settle();
    expect(steps.querySelector('dialog')?.textContent).toContain('only a step number');
    const results = await axe.run(page.root(), {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(
      results.violations.map(
        (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
      ),
    ).toEqual([]);
  }, 30_000);
});

describe('the recipe editor’s equipment, notes, and nutrition (PP4.13a)', () => {
  beforeEach(() => {
    localStorage.clear();
    vi.useFakeTimers({ shouldAdvanceTime: true });
  });
  afterEach(() => {
    vi.useRealTimers();
    localStorage.clear();
  });

  const named = (root: HTMLElement, name: string) =>
    root.querySelector(`[aria-label="${name}"]`) as HTMLInputElement | null;
  const notes = (root: HTMLElement) => root.querySelector('ppa-recipe-notes') as HTMLElement;
  const nutrition = (root: HTMLElement) =>
    root.querySelector(
      'section[aria-labelledby="nutrition-heading"] details',
    ) as HTMLDetailsElement;
  const lastSave = (recipes: FakeRecipes) =>
    recipes.updateCalls.made.at(-1)?.[3] as RecipeContent | undefined;
  const spoken = () => TestBed.inject(PpToaster).announcements().at(-1)?.text;
  const press = (target: Element, key: string, init: KeyboardEventInit = {}) =>
    target.dispatchEvent(
      new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...init }),
    );
  const answering = (recipe: RecipeDetail) => (recipes: FakeRecipes) =>
    recipes.getCalls.answer({ ok: true, status: 200, value: recipe });

  it('shows the equipment a piece to a line, each note in its own box, and the nutrition entered', async () => {
    const page = await open(EDITOR);
    expect(page.input('Equipment').value).toBe('9-inch pie dish');
    expect(named(notes(page.main()), 'Note 1')?.value).toBe('Keeps two days.');
    // Nutrition already entered is shown open.
    expect(nutrition(page.main()).open).toBe(true);
    expect(page.input('Serving size').value).toBe('1 slice');
    expect(page.input('Calories').value).toBe('410.5');
    expect(page.input('Sodium (mg)').value).toBe('');
    expect(page.status()).toBe('Saved');
  });

  it('keeps nutrition closed on a recipe with none, and saves what is entered, exactly', async () => {
    const page = await open(
      EDITOR,
      answering(recipeDetail({ equipment: [], notes: [], nutrition: null })),
    );
    expect(nutrition(page.main()).open).toBe(false);
    expect(notes(page.main()).textContent).toContain('No notes yet.');
    await page.type(page.input('Calories'), '380');
    await page.type(page.input('Fat (g)'), '12.5');
    await page.type(page.input('Equipment'), 'Pie dish\n\nRolling pin');
    await page.pause();
    const sent = lastSave(page.recipes)!;
    expect(sent.equipment).toEqual(['Pie dish', 'Rolling pin']);
    expect(sent.nutrition).toMatchObject({ servingSize: null, calories: 380, fatGrams: 12.5 });
    expect(page.status()).toBe('Saved');
  });

  it('adds a note with focus in its box, and saves it', async () => {
    const page = await open(EDITOR);
    page.button('Add a note').click();
    await page.settle();
    const second = named(notes(page.main()), 'Note 2')!;
    expect(document.activeElement).toBe(second);
    // An empty box is no note: nothing to save yet.
    await page.pause();
    expect(page.recipes.updateCalls.made).toHaveLength(0);
    await page.type(second, 'Use tart apples.\nGranny Smith works.');
    await page.pause();
    expect(lastSave(page.recipes)?.notes).toEqual([
      'Keeps two days.',
      'Use tart apples.\nGranny Smith works.',
    ]);
  });

  it('moves a note with Alt and an arrow, keeping focus on it and saying where it went', async () => {
    const page = await open(EDITOR, answering(recipeDetail({ notes: ['First.', 'Second.'] })));
    const second = named(notes(page.main()), 'Note 2')!;
    second.focus();
    press(second, 'ArrowUp', { altKey: true });
    await page.settle();
    expect(named(notes(page.main()), 'Note 1')?.value).toBe('Second.');
    expect(document.activeElement).toBe(named(notes(page.main()), 'Note 1'));
    expect(spoken()).toBe('Moved. Now note 1 of 2.');
    press(named(notes(page.main()), 'Note 1')!, 'ArrowUp', { altKey: true });
    await page.settle();
    expect(spoken()).toBe('Already first.');
    await page.pause();
    expect(lastSave(page.recipes)?.notes).toEqual(['Second.', 'First.']);
  });

  it('moves by buttons too, which stop at the ends and keep focus where it can be', async () => {
    const page = await open(EDITOR, answering(recipeDetail({ notes: ['First.', 'Second.'] })));
    const button = (label: string) =>
      notes(page.main()).querySelector(`button[aria-label="${label}"]`) as HTMLButtonElement;
    expect(button('Move note 1 up').disabled).toBe(true);
    expect(button('Move note 2 down').disabled).toBe(true);
    button('Move note 1 down').click();
    await page.settle();
    expect(named(notes(page.main()), 'Note 2')?.value).toBe('First.');
    // It reached the end its button points to, so focus went to the other way, as a line's does (PP4.14).
    expect(document.activeElement?.getAttribute('aria-label')).toBe('Move note 2 up');
  });

  it('removes a note with words in it only with an undo, and puts it back where it was', async () => {
    const page = await open(EDITOR);
    (notes(page.main()).querySelector('button[aria-label="Remove note 1"]') as HTMLElement).click();
    await page.settle();
    expect(named(notes(page.main()), 'Note 1')).toBeNull();
    expect(document.activeElement?.textContent?.trim()).toBe('Add a note');
    const toast = TestBed.inject(PpToaster).toasts().at(-1)!;
    expect(toast.message).toBe('Note 1 removed.');
    toast.action!.run();
    await page.settle();
    expect(named(notes(page.main()), 'Note 1')?.value).toBe('Keeps two days.');
    expect(document.activeElement).toBe(named(notes(page.main()), 'Note 1'));
  });

  // From design review: an Undo belongs to the recipe its note came from, and is taken down on leaving it.
  it('takes down a note’s Undo on going to another recipe, and never puts the note there', async () => {
    const page = await open(EDITOR, (r) => {
      r.getCalls.answer(
        { ok: true, status: 200, value: PIE },
        {
          ok: true,
          status: 200,
          value: recipeDetail({ id: 'r2', title: 'Plum tart', notes: ['Plum note.'] }),
        },
      );
    });
    (notes(page.main()).querySelector('button[aria-label="Remove note 1"]') as HTMLElement).click();
    await page.settle();
    const toasts = TestBed.inject(PpToaster);
    const toast = toasts.toasts().at(-1)!;
    expect(toast.message).toBe('Note 1 removed.');

    await page.go('/dashboard/sites/apple-pie/recipes/r2');
    expect(page.h1()).toBe('Plum tart');
    expect(toasts.toasts().some((t) => t.id === toast.id)).toBe(false);
    toast.action!.run();
    await page.settle();
    expect(named(notes(page.main()), 'Note 1')?.value).toBe('Plum note.');
    expect(named(notes(page.main()), 'Note 2')).toBeNull();
  });

  it('keeps the Undo offered when there is no room for the note yet', async () => {
    const twenty = Array.from({ length: 20 }, (_, i) => `Note ${i + 1}.`);
    const page = await open(EDITOR, answering(recipeDetail({ notes: twenty })));
    expect(page.button('Add a note').hasAttribute('disabled')).toBe(true);
    (notes(page.main()).querySelector('button[aria-label="Remove note 1"]') as HTMLElement).click();
    await page.settle();
    page.button('Add a note').click();
    await page.settle();
    await page.type(named(notes(page.main()), 'Note 20')!, 'A new one.');
    const toasts = TestBed.inject(PpToaster);
    toasts.toasts().at(-1)!.action!.run();
    await page.settle();
    const again = toasts.toasts().at(-1)!;
    expect(again.message).toBe('A recipe can have up to 20 notes. Remove one, then press Undo.');
    expect(again.action?.label).toBe('Undo');
  });

  it('marks an amount it cannot read at its box, and sends nothing', async () => {
    const page = await open(EDITOR);
    await page.type(page.input('Sugar (g)'), '12 g');
    await page.pause();
    expect(page.recipes.updateCalls.made).toHaveLength(0);
    expect(page.input('Sugar (g)').getAttribute('aria-invalid')).toBe('true');
    expect(page.field('Sugar (g)')?.textContent).toContain('Enter a number, like 12 or 4.5.');
  });

  it('shows the server’s errors on the note, the line, and the amount they are about, opening nutrition', async () => {
    const page = await open(EDITOR, (r) => {
      answering(recipeDetail({ nutrition: null, notes: ['First.', 'Second.'] }))(r);
      r.updateCalls.answer(
        refused(400, 'validation-failed', 'Check the recipe.', {
          'content.notes[1]': ['Keep this to 2,000 characters.'],
          'content.equipment[1]': ['Keep this to 200 characters.'],
          'content.nutrition.calories': [
            'Enter an amount from 0 to 9,999,999.99, with at most two decimal places.',
          ],
        }),
      );
    });
    expect(nutrition(page.main()).open).toBe(false);
    await page.type(page.input('Equipment'), 'Pie dish\nA very long rolling pin');
    await page.pause();
    const second = named(notes(page.main()), 'Note 2')!;
    expect(second.getAttribute('aria-invalid')).toBe('true');
    expect(
      page.root().querySelector(`#${second.getAttribute('aria-describedby')}`)?.textContent,
    ).toContain('Keep this to 2,000 characters.');
    expect(page.field('Equipment')?.textContent).toContain(
      '“A very long rolling pin”: Keep this to 200 characters.',
    );
    expect(nutrition(page.main()).open).toBe(true);
    expect(page.field('Calories')?.textContent).toContain('at most two decimal places');
    expect(page.notices().join(' ')).not.toContain('Something else in this recipe needs fixing');
  });

  it('shows a recipe the caller may only read with nothing to add, move, or remove', async () => {
    const page = await open(EDITOR, answering(recipeDetail({ canEdit: false })));
    expect(named(notes(page.main()), 'Note 1')?.readOnly).toBe(true);
    expect(notes(page.main()).querySelectorAll('button')).toHaveLength(0);
    expect(page.input('Equipment').readOnly).toBe(true);
    expect(page.input('Calories').readOnly).toBe(true);
  });

  it('passes axe with nutrition open, a note’s error, and an amount it cannot read', async () => {
    const page = await open(EDITOR, (r) =>
      r.updateCalls.answer(
        refused(400, 'validation-failed', 'Check the recipe.', {
          'content.notes[0]': ['Keep this to 2,000 characters.'],
        }),
      ),
    );
    await page.type(named(notes(page.main()), 'Note 1')!, 'Keeps two days, covered.');
    await page.pause();
    await page.type(page.input('Protein (g)'), 'lots');
    const results = await axe.run(page.root(), {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(
      results.violations.map(
        (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
      ),
    ).toEqual([]);
  }, 30_000);
});
