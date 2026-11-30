import AxeBuilder from '@axe-core/playwright';
import { expect, Page, Route, test } from '@playwright/test';
import { PHONE, phoneProblems } from './phone';

/*
 * The recipe editor in a browser (PP4.13, PNFR-007, PP4.14), with the gateway and the API stood in for at the network:
 * making a recipe by keyboard, saving every pause, keeping what was typed through a lost connection and a reload, a
 * recipe changed somewhere else, one the caller may only read, pasting and reviewing a list, moving lines by keyboard
 * alone, the preview by size, units, and servings (PP4.15), and axe with contrast on in both modes. What the server
 * keeps, reads, and refuses is proven in its own tests; here only what the screen sends and does with each answer is.
 */

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const VIEW = {
  stage: 'complete',
  accountId: '7f1f5c9a-1d2b-4c3d-9e4f-5a6b7c8d9e0f',
  email: 'cook@example.test',
  emailVerified: true,
  secondFactorVerified: false,
};
const APPLE = {
  slug: 'apple-pie',
  name: 'Apple Pie Club',
  status: 'live',
  role: 'editor',
  host: 'apple-pie.pantrypress.app',
  tagline: '',
  timeZone: 'America/Chicago',
  reviewRequired: false,
  locale: 'en-US',
  createdAt: '2026-10-01T12:00:00Z',
};
const VOCABULARY = {
  courses: [
    { code: 'dessert', name: 'Dessert' },
    { code: 'bread', name: 'Bread' },
  ],
  cuisines: [{ code: 'american', name: 'American' }],
  diets: [{ code: 'vegan', name: 'Vegan' }],
  allergens: [{ code: 'milk', name: 'Milk' }],
};

const PIE_ID = '3c1d6e0a-4b5f-4e2a-9d8c-7b6a5f4e3d2c';
const NEW_ID = 'b0f2c1e4-0000-4000-8000-000000000001';
const LIBRARY = '/dashboard/sites/apple-pie/recipes';

type Recipe = Record<string, unknown> & { id: string; version: string; canEdit: boolean };

function recipe(id: string, content: Record<string, unknown>, extra: Partial<Recipe> = {}): Recipe {
  return {
    summary: null,
    yield: null,
    yieldUnit: null,
    prepMinutes: null,
    cookMinutes: null,
    additionalMinutes: null,
    additionalTimeLabel: null,
    videoUrl: null,
    nutrition: null,
    ingredientGroups: [],
    stepGroups: [],
    equipment: [],
    notes: [],
    keywords: [],
    courses: [],
    cuisines: [],
    diets: [],
    allergens: [],
    ...content,
    id,
    version: 'v1',
    createdAt: '2026-11-01T12:00:00Z',
    updatedAt: '2026-11-14T18:30:00Z',
    archivedAt: null,
    canEdit: true,
    ...extra,
  };
}

let minted = 0;

type PartsIn = {
  ingredientGroups?: {
    id: string | null;
    heading: string | null;
    lines: { id: string | null; originalText: string }[];
  }[];
  stepGroups?: {
    id: string | null;
    heading: string | null;
    steps: { id: string | null; text: string }[];
  }[];
};

/**
 * A save's parts as the API answers them (PP4.11): in the order sent, a part sent with no id given one, and every line
 * read. The stand-in reads a line starting with `?` as one it cannot read.
 */
function answerParts(content: PartsIn) {
  const mint = (prefix: string) => `${prefix}-${(minted += 1)}`;
  return {
    ingredientGroups: (content.ingredientGroups ?? []).map((group) => ({
      id: group.id ?? mint('g'),
      heading: group.heading,
      lines: group.lines.map((line) => {
        const unread = line.originalText.startsWith('?');
        return {
          id: line.id ?? mint('l'),
          originalText: line.originalText,
          status: unread ? 'unparsed' : 'parsed',
          problem: unread ? 'unreadable-quantity' : null,
          quantity: null,
          quantitySpan: null,
          unitCode: null,
          unitSpan: null,
          item: unread ? null : line.originalText,
          note: null,
        };
      }),
    })),
    stepGroups: (content.stepGroups ?? []).map((group) => ({
      id: group.id ?? mint('sg'),
      heading: group.heading,
      steps: group.steps.map((step) => ({ id: step.id ?? mint('st'), text: step.text })),
    })),
  };
}

/** A pasted list read the way PP4.6 does, enough for the screen: a line ending in a colon is a heading. */
function readPaste(text: string, kind: 'ingredients' | 'steps') {
  const groups: Record<string, unknown>[] = [];
  let current: { lines?: unknown[]; steps?: unknown[] } | null = null;
  for (const line of text.split(/\r?\n/)) {
    if (line.trim() === '') {
      continue;
    }
    if (line.trim().endsWith(':')) {
      const heading = line.trim().slice(0, -1);
      current = { [kind === 'ingredients' ? 'lines' : 'steps']: [] };
      groups.push({
        heading,
        headingOriginalText: line,
        headingSpan: { start: 0, length: heading.length },
        ...current,
      });
      continue;
    }
    if (current === null) {
      current = { [kind === 'ingredients' ? 'lines' : 'steps']: [] };
      groups.push({ heading: null, headingOriginalText: null, headingSpan: null, ...current });
    }
    if (kind === 'ingredients') {
      const unread = line.startsWith('?');
      current.lines!.push({
        originalText: line,
        status: unread ? 'unparsed' : 'parsed',
        problem: unread ? 'unreadable-quantity' : null,
        quantity: null,
        quantitySpan: null,
        style: null,
        unitCode: null,
        unitSpan: null,
        item: unread ? null : line,
        note: null,
      });
    } else {
      const marker = /^\d+\.\s*/.exec(line)?.[0] ?? '';
      const step = line.slice(marker.length);
      current.steps!.push({
        originalText: line,
        text: step,
        textSpan: { start: marker.length, length: step.length },
        problem: step === '' ? 'no-text' : null,
      });
    }
  }
  return { groups };
}

/**
 * A recipe's preview the way PP4.15 answers it, enough for the screen: each line not at 1x as written reads
 * `[n/d units] words`, a line starting with `?` stays as written and is flagged, and steps in US or metric read
 * `[units] words`. The issues are the post's three, and a summary or ingredients when the recipe has none.
 */
function answerPreview(current: Recipe, servings: number | null) {
  const units = ['as-written', 'us', 'metric'];
  const low = (
    current['yield'] as { kind: string; low: { numerator: number; denominator: number } } | null
  )?.low;
  const whole = low && low.denominator === 1 ? low.numerator : null;
  const sizes = [
    [1, 2],
    [1, 1],
    [2, 1],
    [3, 1],
  ].map(([numerator, denominator]) => ({
    factor: { numerator, denominator },
    servings: null as number | null,
  }));
  if (servings !== null && whole !== null) {
    sizes.push({ factor: { numerator: servings, denominator: whole }, servings });
  }
  const groups = (current['ingredientGroups'] ?? []) as {
    id: string;
    heading: string | null;
    lines: { id: string; originalText: string }[];
  }[];
  const stepGroups = (current['stepGroups'] ?? []) as {
    id: string;
    heading: string | null;
    steps: { id: string; text: string }[];
  }[];
  const issues = [
    { code: 'image-missing', severity: 'required', from: 'the-post' },
    { code: 'author-missing', severity: 'recommended', from: 'the-post' },
    { code: 'date-published-missing', severity: 'recommended', from: 'the-post' },
  ];
  if (!current['summary']) {
    issues.push({ code: 'description-missing', severity: 'recommended', from: 'this-recipe' });
  }
  if (groups.every((g) => g.lines.length === 0)) {
    issues.push({ code: 'ingredients-missing', severity: 'recommended', from: 'this-recipe' });
  }
  if (current['nutrition'] && !current['yield']) {
    issues.unshift({
      code: 'yield-missing-for-nutrition',
      severity: 'required',
      from: 'this-recipe',
    });
  }
  return {
    recipeId: current.id,
    version: current.version,
    offersServings: whole !== null,
    variants: sizes.flatMap((size) =>
      units.map((unit) => {
        const unchanged =
          size.factor.numerator === size.factor.denominator && unit === 'as-written';
        // Halving stands in for a size whose amounts round.
        const rounded = size.factor.numerator * 2 === size.factor.denominator;
        return {
          factor: size.factor,
          servings: size.servings,
          units: unit,
          yield:
            whole === null
              ? null
              : {
                  text: `${(whole * size.factor.numerator) / size.factor.denominator} ${current['yieldUnit'] ?? ''}`.trim(),
                  isRounded: rounded,
                },
          ingredientGroups: groups.map((g) => ({
            id: g.id,
            heading: g.heading,
            lines: g.lines.map((l) => {
              const kept = l.originalText.startsWith('?');
              return {
                id: l.id,
                text:
                  unchanged || kept
                    ? l.originalText
                    : `[${size.factor.numerator}/${size.factor.denominator} ${unit}] ${l.originalText}`,
                unscaled: kept && !unchanged ? 'unparsed' : null,
                isRounded: rounded && !kept,
                isConverted: !kept && unit !== 'as-written',
              };
            }),
          })),
        };
      }),
    ),
    steps: units.map((unit) => ({
      units: unit,
      groups: stepGroups.map((g) => ({
        id: g.id,
        heading: g.heading,
        steps: g.steps.map((s) => ({
          id: s.id,
          text: unit === 'as-written' ? s.text : `[${unit}] ${s.text}`,
          isConverted: unit !== 'as-written',
        })),
      })),
    })),
    issues,
  };
}

/** Answers the admin surface for one browser, keeping recipes the way the API would, versions and replays included. */
async function standIn(page: Page) {
  const recipes = new Map<string, Recipe>([
    [
      PIE_ID,
      recipe(PIE_ID, {
        title: 'Apple pie',
        summary: 'A deep-dish pie.',
        prepMinutes: 30,
        cookMinutes: 75,
        yield: { kind: 'amount', low: { numerator: 8, denominator: 1 }, high: null },
        yieldUnit: 'servings',
        courses: ['dessert'],
      }),
    ],
    ['r2', recipe('r2', { title: 'Plum tart' }, { canEdit: false })],
  ]);
  const replays = new Map<string, Recipe>();
  const pastes: string[] = [];
  const saves: { method: string; key: string | null; body: Record<string, unknown> }[] = [];
  const previews: (string | null)[] = [];
  const state = { offline: false, versions: 1, previewDown: false };

  const json = (route: Route, status: number, body?: unknown) =>
    route.fulfill({
      status,
      contentType: status >= 400 ? 'application/problem+json' : 'application/json',
      body: body === undefined ? '' : JSON.stringify(body),
    });

  await page.route('**/api/v1/**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname.replace('/api/v1/', '');
    const method = request.method();
    if (path === 'account/session') {
      return json(route, 200, VIEW);
    }
    if (path === 'sites') {
      return json(route, 200, { items: [APPLE], nextCursor: null });
    }
    if (path === 'sites/apple-pie') {
      return json(route, 200, APPLE);
    }
    if (path === 'sites/apple-pie/recipes/vocabulary') {
      return json(route, 200, VOCABULARY);
    }
    const paste = /^sites\/apple-pie\/recipes\/paste\/(ingredients|steps)$/.exec(path);
    if (paste && method === 'POST') {
      const body = request.postDataJSON() as { text: string };
      pastes.push(body.text);
      return json(route, 200, readPaste(body.text, paste[1] as 'ingredients' | 'steps'));
    }
    if (path === 'sites/apple-pie/recipes' && method === 'GET') {
      const items = [...recipes.values()].map((r) => ({
        id: r.id,
        title: r.title,
        updatedAt: r.updatedAt,
        archivedAt: null,
        canEdit: r.canEdit,
      }));
      return json(route, 200, { items, nextCursor: null });
    }
    if ((method === 'POST' || method === 'PUT') && state.offline) {
      return route.abort('internetdisconnected');
    }
    const key = request.headers()['idempotency-key'] ?? null;
    if (path === 'sites/apple-pie/recipes' && method === 'POST') {
      const body = request.postDataJSON() as Record<string, unknown>;
      saves.push({ method, key, body });
      const made =
        replays.get(key ?? '') ??
        recipe(NEW_ID, { ...body, ...answerParts(body) }, { version: `v${++state.versions}` });
      replays.set(key ?? '', made);
      recipes.set(made.id, made);
      return json(route, 201, made);
    }
    const preview = /^sites\/apple-pie\/recipes\/([\w-]+)\/preview$/.exec(path);
    if (preview && method === 'GET') {
      const servings = url.searchParams.get('servings');
      previews.push(servings);
      if (state.previewDown) {
        return route.abort('internetdisconnected');
      }
      const current = recipes.get(preview[1]);
      return current
        ? json(route, 200, answerPreview(current, servings === null ? null : Number(servings)))
        : json(route, 404, { status: 404, code: 'recipe-not-found', title: 'No recipe.' });
    }
    const one = /^sites\/apple-pie\/recipes\/([\w-]+)$/.exec(path);
    if (one) {
      const current = recipes.get(one[1]);
      if (!current) {
        return json(route, 404, { status: 404, code: 'recipe-not-found', title: 'No recipe.' });
      }
      if (method === 'GET') {
        return json(route, 200, current);
      }
      if (method === 'PUT') {
        const body = request.postDataJSON() as {
          version: string;
          content: Record<string, unknown>;
        };
        saves.push({ method, key, body });
        const replay = replays.get(key ?? '');
        if (replay) {
          return json(route, 200, replay);
        }
        if (body.version !== current.version) {
          return json(route, 409, {
            status: 409,
            code: 'recipe-changed',
            title: 'This recipe changed since you opened it.',
          });
        }
        const next = {
          ...current,
          ...body.content,
          ...answerParts(body.content),
          version: `v${++state.versions}`,
        };
        recipes.set(next.id, next);
        replays.set(key ?? '', next);
        return json(route, 200, next);
      }
    }
    return json(route, 404, { status: 404, code: 'not-found', title: "We couldn't find that." });
  });

  return {
    recipes,
    saves,
    pastes,
    previews,
    state,
    /** Someone else saves the recipe, moving its version. */
    changeElsewhere(id: string, content: Record<string, unknown>) {
      const current = recipes.get(id)!;
      recipes.set(id, { ...current, ...content, version: `v${++state.versions}` });
    },
  };
}

const status = (page: Page) => page.locator('pp-save-status .words');

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  return results.violations.map(
    (v) => `${v.id}: ${v.nodes.map((node) => node.target.join(' ')).join(', ')}`,
  );
}

test('makes a recipe by keyboard: it saves with its title, gets its address, and keeps focus', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto(LIBRARY);
  await page.getByRole('link', { name: 'New recipe' }).first().click();
  await expect(page.getByRole('heading', { level: 1, name: 'New recipe' })).toBeVisible();
  await expect(page).toHaveURL(`${LIBRARY}/new`);

  const title = page.getByRole('textbox', { name: 'Title' });
  await title.focus();
  await page.keyboard.type('Plum tart');
  await expect(status(page)).toHaveText('Saved');
  await expect(page).toHaveURL(`${LIBRARY}/${NEW_ID}`);
  // The address changed under the person typing; focus stayed in the box.
  await expect(title).toBeFocused();
  await page.keyboard.type(', rustic');
  await expect(status(page)).toHaveText('Saved');
  expect(api.saves.map((s) => s.method)).toEqual(['POST', 'PUT']);
  expect(api.recipes.get(NEW_ID)?.['title']).toBe('Plum tart, rustic');

  await page.reload();
  await expect(page.getByRole('textbox', { name: 'Title' })).toHaveValue('Plum tart, rustic');
});

test('saves each pause in times and yield, within two seconds', async ({ page }) => {
  const api = await standIn(page);
  await page.goto(`${LIBRARY}/${PIE_ID}`);
  await expect(page.getByRole('heading', { level: 1, name: 'Apple pie' })).toBeVisible();
  await expect(page.getByText('Total time:')).toHaveText('Total time: 1 hr 45 min');

  const additional = page.getByRole('group', { name: 'Additional time' });
  await additional.getByRole('textbox', { name: 'Minutes' }).fill('45');
  await page.getByRole('textbox', { name: "What it's for" }).fill('Cooling');
  await page.getByRole('textbox', { name: 'Up to' }).fill('10');
  const started = Date.now();
  await expect(status(page)).toHaveText('Saved', { timeout: 5000 });
  expect(Date.now() - started).toBeLessThan(4000);
  const saved = api.recipes.get(PIE_ID)!;
  expect([saved['additionalMinutes'], saved['additionalTimeLabel']]).toEqual([45, 'Cooling']);
  expect(saved['yield']).toEqual({
    kind: 'range',
    low: { numerator: 8, denominator: 1 },
    high: { numerator: 10, denominator: 1 },
  });
  await expect(page.getByText('Total time:')).toHaveText('Total time: 2 hr 30 min');
});

test('keeps what was typed through a lost connection and a reload, then saves it', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto(`${LIBRARY}/${PIE_ID}`);
  await expect(status(page)).toHaveText('Saved');

  api.state.offline = true;
  await page.getByRole('textbox', { name: 'Summary' }).fill('Typed with no connection.');
  await expect(status(page)).toHaveText('Not saved yet. Trying again…');
  await expect(page.locator('pp-save-status .detail')).toHaveText(
    'Your changes are kept on this device.',
  );

  await page.reload();
  await expect(page.getByRole('textbox', { name: 'Summary' })).toHaveValue(
    'Typed with no connection.',
  );

  api.state.offline = false;
  await expect(status(page)).toHaveText('Saved', { timeout: 40_000 });
  expect(api.recipes.get(PIE_ID)?.['summary']).toBe('Typed with no connection.');
  // A save that may have landed went again under its own key.
  const keys = api.saves.map((s) => s.key);
  expect(new Set(keys).size).toBe(1);
});

test('stops on a recipe changed somewhere else, and keeps my changes over the newer copy', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto(`${LIBRARY}/${PIE_ID}`);
  await expect(status(page)).toHaveText('Saved');
  api.changeElsewhere(PIE_ID, { summary: 'Their summary' });

  await page.getByRole('textbox', { name: 'Title' }).fill('My apple pie');
  await expect(
    page.getByRole('main').getByText('This recipe was changed somewhere else'),
  ).toBeVisible();
  await page.getByRole('button', { name: 'Keep my changes' }).click();
  await expect(status(page)).toHaveText('Saved');
  const saved = api.recipes.get(PIE_ID)!;
  expect([saved['title'], saved['summary']]).toEqual(['My apple pie', 'Their summary']);
  await expect(page.getByRole('textbox', { name: 'Summary' })).toHaveValue('Their summary');
});

test('shows a recipe the caller may not change, with nothing to type in', async ({ page }) => {
  await standIn(page);
  await page.goto(LIBRARY);
  await page.getByRole('link', { name: 'Plum tart' }).click();
  await expect(page.getByRole('main').getByText('You can view this recipe')).toBeVisible();
  // Read-only, never disabled: the words stay reachable, readable in full, and copyable.
  await expect(page.getByRole('textbox', { name: 'Title' })).not.toBeEditable();
  await expect(page.getByRole('textbox', { name: 'Title' })).toBeEnabled();
  await expect(page.locator('pp-save-status')).toHaveCount(0);
});

for (const mode of ['light', 'dark'] as const) {
  test(`the editor's warning and error states have no accessibility violations in ${mode} mode`, async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme: mode });
    const api = await standIn(page);
    await page.goto(`${LIBRARY}/${PIE_ID}`);
    await expect(status(page)).toHaveText('Saved');

    // Errors this screen marks itself, at a time and the yield.
    await page.getByRole('textbox', { name: 'Cook time, hours' }).fill('one');
    await page.getByRole('textbox', { name: 'Makes' }).fill('eight');
    await expect(status(page)).toHaveText('Not saved');
    expect(await violations(page)).toEqual([]);
    await page.getByRole('textbox', { name: 'Cook time, hours' }).fill('1');
    await page.getByRole('textbox', { name: 'Makes' }).fill('8');
    await expect(status(page)).toHaveText('Saved');

    // Trying again with no connection.
    api.state.offline = true;
    await page.getByRole('textbox', { name: 'Summary' }).fill('Offline');
    await expect(status(page)).toHaveText('Not saved yet. Trying again…');
    expect(await violations(page)).toEqual([]);
    api.state.offline = false;
    await expect(status(page)).toHaveText('Saved', { timeout: 40_000 });

    // Changed somewhere else.
    api.changeElsewhere(PIE_ID, { summary: 'Theirs' });
    await page.getByRole('textbox', { name: 'Title' }).fill('Mine');
    await expect(
      page.getByRole('main').getByText('This recipe was changed somewhere else'),
    ).toBeVisible();
    expect(await violations(page)).toEqual([]);

    // One the caller may only read.
    await page.goto(`${LIBRARY}/r2`);
    await expect(page.getByRole('main').getByText('You can view this recipe')).toBeVisible();
    expect(await violations(page)).toEqual([]);
  });

  test(`the editor has no accessibility violations in ${mode} mode`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: mode });
    await standIn(page);
    await page.goto(`${LIBRARY}/${PIE_ID}`);
    await expect(page.getByRole('textbox', { name: 'Title' })).toHaveValue('Apple pie');
    await page.getByText('More details').click();
    await page.getByRole('textbox', { name: 'Summary' }).fill('Changed');
    await expect(status(page)).toHaveText('Saved');
    expect(await violations(page)).toEqual([]);

    await page.goto(`${LIBRARY}/new`);
    await expect(page.getByRole('heading', { level: 1, name: 'New recipe' })).toBeVisible();
    expect(await violations(page)).toEqual([]);
  });
}

test('pastes a list, reviews it, moves lines by keyboard alone, and keeps it all through a reload', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto(`${LIBRARY}/${PIE_ID}`);
  await expect(status(page)).toHaveText('Saved');
  const ingredients = page.locator('ppa-recipe-parts').filter({
    has: page.getByRole('heading', { level: 2, name: 'Ingredients' }),
  });

  await ingredients.getByRole('button', { name: 'Paste a list' }).click();
  const dialog = page.getByRole('dialog', { name: 'Paste ingredients' });
  await expect(dialog).toBeVisible();
  await page.keyboard.type('For the crust:');
  await page.keyboard.press('Enter');
  await page.keyboard.type('2 ½ cups flour');
  await page.keyboard.press('Enter');
  await page.keyboard.type('? a knob of butter');
  await page.keyboard.press('Enter');
  await page.keyboard.type('1 egg');
  await dialog.getByRole('button', { name: 'Read the list' }).click();
  await expect(dialog.getByRole('heading', { name: 'Check what we read' })).toBeFocused();
  await expect(dialog.getByText('1 is marked for a look.', { exact: false })).toBeVisible();
  await dialog.getByRole('button', { name: 'Add 3 ingredients' }).click();
  await expect(dialog).toBeHidden();
  await expect(status(page)).toHaveText('Saved');
  expect(api.pastes).toEqual(['For the crust:\n2 ½ cups flour\n? a knob of butter\n1 egg']);

  // The server could not read one line: it is flagged, and kept exactly.
  const butter = ingredients.getByRole('textbox', { name: 'Ingredient 2' });
  await expect(butter).toHaveValue('? a knob of butter');
  await expect(butter).toHaveAccessibleDescription(/We couldn't read the amount in this line/);

  // Moved by keyboard alone: focus stays on the line.
  const egg = ingredients.getByRole('textbox', { name: 'Ingredient 3' });
  await egg.focus();
  await page.keyboard.press('Alt+ArrowUp');
  await page.keyboard.press('Alt+ArrowUp');
  await expect(ingredients.getByRole('textbox', { name: 'Ingredient 1' })).toHaveValue('1 egg');
  await expect(ingredients.getByRole('textbox', { name: 'Ingredient 1' })).toBeFocused();
  await expect(status(page)).toHaveText('Saved');
  // And by its buttons, with nothing dragged.
  await ingredients.getByRole('button', { name: 'Move ingredient 3 up' }).click();
  await expect(ingredients.getByRole('textbox', { name: 'Ingredient 2' })).toHaveValue(
    '? a knob of butter',
  );
  await expect(status(page)).toHaveText('Saved');

  const lines = () =>
    (
      api.recipes.get(PIE_ID)!['ingredientGroups'] as {
        heading: string | null;
        lines: { id: string; originalText: string }[];
      }[]
    ).map((g) => [g.heading, ...g.lines.map((l) => l.originalText)]);
  expect(lines()).toEqual([['For the crust', '1 egg', '? a knob of butter', '2 ½ cups flour']]);
  // Every save after the first named the lines it had made: none was added twice.
  const ids = (
    api.recipes.get(PIE_ID)!['ingredientGroups'] as { lines: { id: string }[] }[]
  )[0].lines.map((l) => l.id);
  expect(new Set(ids).size).toBe(3);

  await page.reload();
  await expect(ingredients.getByRole('textbox', { name: 'Ingredient 1' })).toHaveValue('1 egg');
  await expect(
    ingredients.getByRole('textbox', { name: 'Ingredient 2' }),
  ).toHaveAccessibleDescription(/We couldn't read the amount in this line/);
});

for (const mode of ['light', 'dark'] as const) {
  test(`the ingredients, steps, and paste review have no accessibility violations in ${mode} mode`, async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme: mode });
    const api = await standIn(page);
    api.changeElsewhere(PIE_ID, {
      ...answerParts({
        ingredientGroups: [
          {
            id: null,
            heading: 'For the crust',
            lines: [{ id: null, originalText: '2 ½ cups flour' }],
          },
          {
            id: null,
            heading: 'For the filling',
            lines: [{ id: null, originalText: '? some apples' }],
          },
        ],
        stepGroups: [{ id: null, heading: null, steps: [{ id: null, text: 'Make the crust.' }] }],
      }),
    });
    await page.goto(`${LIBRARY}/${PIE_ID}`);
    await expect(status(page)).toHaveText('Saved');
    await expect(page.getByText("1 line couldn't be read.")).toBeVisible();
    expect(await violations(page)).toEqual([]);

    const steps = page.locator('ppa-recipe-parts').filter({
      has: page.getByRole('heading', { level: 2, name: 'Steps' }),
    });
    await steps.getByRole('button', { name: 'Paste a list' }).click();
    const dialog = page.getByRole('dialog', { name: 'Paste steps' });
    await dialog.getByRole('textbox', { name: 'Your steps' }).fill('Whisk the eggs:\n1. Bake.\n2.');
    await dialog.getByRole('button', { name: 'Read the list' }).click();
    await expect(dialog.getByRole('heading', { name: 'Check what we read' })).toBeVisible();
    await expect(dialog.getByText('only a step number', { exact: false })).toBeVisible();
    expect(await violations(page)).toEqual([]);
  });
}

/** The recipe with lines and steps to preview, saved as the API would hold it. */
function withParts(api: Awaited<ReturnType<typeof standIn>>) {
  api.changeElsewhere(PIE_ID, {
    ...answerParts({
      ingredientGroups: [
        {
          id: null,
          heading: null,
          lines: [
            { id: null, originalText: '2 cups flour' },
            { id: null, originalText: '? a knob of butter' },
          ],
        },
      ],
      stepGroups: [{ id: null, heading: null, steps: [{ id: null, text: 'Bake at 425°F.' }] }],
    }),
  });
}

test('previews the saved recipe by size, units, and servings, by keyboard, and follows each save', async ({
  page,
}) => {
  const api = await standIn(page);
  withParts(api);
  await page.goto(`${LIBRARY}/${PIE_ID}`);
  const preview = page.locator('ppa-recipe-preview');
  const lines = preview.locator('.line-text');
  await expect(lines).toHaveText(['2 cups flour', '? a knob of butter']);
  await expect(preview.getByText('Makes 8 servings')).toBeVisible();

  // The arrow keys move between the sizes, as radios do; nothing is asked of the server.
  const asked = api.previews.length;
  await preview.getByRole('radio', { name: 'Original (1×)' }).focus();
  await page.keyboard.press('ArrowDown');
  await expect(preview.getByRole('radio', { name: 'Double (2×)' })).toBeChecked();
  await expect(preview.getByRole('radio', { name: 'Double (2×)' })).toBeFocused();
  await expect(lines).toHaveText(['[2/1 as-written] 2 cups flour', '? a knob of butter']);
  await expect(
    preview.getByText("Kept as you wrote it: we couldn't read this line."),
  ).toBeVisible();
  await expect(preview.locator('.line').nth(1)).toHaveAccessibleDescription(
    "Kept as you wrote it: we couldn't read this line.",
  );

  await preview.getByRole('radio', { name: 'Metric grams and °C' }).check();
  await expect(lines.first()).toHaveText('[2/1 metric] 2 cups flour');
  await expect(preview.locator('.step')).toHaveText(['[metric] Bake at 425°F.']);
  expect(api.previews.length).toBe(asked);

  // A number of servings is asked for.
  await preview.getByRole('radio', { name: 'Servings' }).check();
  await preview.getByRole('textbox', { name: 'How many servings' }).fill('12');
  await expect(lines.first()).toHaveText('[12/8 metric] 2 cups flour');
  await expect(preview.getByText('Makes 12 servings')).toBeVisible();
  expect(api.previews.at(-1)).toBe('12');

  // The summary is saved, and the preview asked for again no longer lists it.
  await expect(preview.getByText('A summary that describes the recipe.')).toHaveCount(0);
  await page.getByRole('textbox', { name: 'Summary' }).fill('');
  await expect(status(page)).toHaveText('Saved');
  await expect(preview.getByText('A summary that describes the recipe.')).toBeVisible();
  await page.getByRole('textbox', { name: 'Summary' }).fill('A deep-dish pie.');
  await expect(status(page)).toHaveText('Saved');
  await expect(preview.getByText('A summary that describes the recipe.')).toHaveCount(0);
  await expect(
    preview.getByText('This recipe has everything search results ask of it.'),
  ).toBeVisible();
});

test('keeps the last preview when it cannot be updated, and tries again', async ({ page }) => {
  const api = await standIn(page);
  withParts(api);
  await page.goto(`${LIBRARY}/${PIE_ID}`);
  const preview = page.locator('ppa-recipe-preview');
  await expect(preview.locator('.line-text').first()).toHaveText('2 cups flour');

  api.state.previewDown = true;
  await page.getByRole('textbox', { name: 'Summary' }).fill('Changed');
  await expect(status(page)).toHaveText('Saved');
  await expect(preview.getByText('This preview may be out of date')).toBeVisible({
    timeout: 15_000,
  });
  await expect(preview.locator('.line-text').first()).toHaveText('2 cups flour');

  api.state.previewDown = false;
  await preview.getByRole('button', { name: 'Try again' }).click();
  await expect(preview.getByText('This preview may be out of date')).toHaveCount(0);
});

for (const mode of ['light', 'dark'] as const) {
  test(`the preview has no accessibility violations in ${mode} mode`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: mode });
    const api = await standIn(page);
    withParts(api);
    await page.goto(`${LIBRARY}/${PIE_ID}`);
    const preview = page.locator('ppa-recipe-preview');
    await expect(preview.locator('.line-text').first()).toHaveText('2 cups flour');
    await preview.getByRole('radio', { name: 'Half (½×)' }).check();
    await preview.getByRole('radio', { name: 'US cups and °F' }).check();
    await expect(preview.locator('.flag')).toBeVisible();
    await expect(preview.locator('.line .rounded')).toBeVisible();
    await expect(preview.locator('.yield .rounded')).toBeVisible();
    await expect(preview.locator('.ready')).toBeVisible();
    expect(await violations(page)).toEqual([]);

    await preview.getByRole('radio', { name: 'Servings' }).check();
    await preview.getByRole('textbox', { name: 'How many servings' }).fill('lots');
    await expect(
      preview.getByText('Enter a whole number of servings from 1 to 1,000.'),
    ).toBeVisible();
    api.state.previewDown = true;
    await page.getByRole('textbox', { name: 'Summary' }).fill('');
    // A save, then the preview's pause, then its refused question: slower than one wait under a full parallel run.
    await expect(status(page)).toHaveText('Saved');
    await expect(preview.getByText('This preview may be out of date')).toBeVisible({
      timeout: 15_000,
    });
    expect(await violations(page)).toEqual([]);

    // Something the recipe needs, listed, and the photo its post is asked for.
    api.state.previewDown = false;
    api.recipes.set(
      'r3',
      recipe('r3', {
        title: 'Plum jam',
        summary: 'Sweet.',
        nutrition: { servingSize: '1 spoon', calories: 40 },
      }),
    );
    await page.goto(`${LIBRARY}/r3`);
    await expect(preview.getByText('Needed for a recipe search result:')).toBeVisible();
    await expect(preview.locator('.photo')).toBeVisible();
    expect(await violations(page)).toEqual([]);

    // No preview at all.
    api.state.previewDown = true;
    await page.goto(`${LIBRARY}/${PIE_ID}`);
    await expect(preview.getByText("We couldn't show the preview")).toBeVisible();
    expect(await violations(page)).toEqual([]);
  });
}

// PP4.13a: equipment, notes, and nutrition, typed and saved like the rest of the recipe, by keyboard alone.
test('saves equipment, a note, and nutrition per serving, by keyboard, and keeps them through a reload', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto(`${LIBRARY}/${PIE_ID}`);
  await expect(page.getByRole('heading', { level: 1, name: 'Apple pie' })).toBeVisible();

  await page.getByRole('textbox', { name: 'Equipment' }).fill('9-inch pie dish\nRolling pin');

  const notes = page.getByRole('group', { name: 'Notes' });
  await expect(notes.getByText('No notes yet.')).toBeVisible();
  await notes.getByRole('button', { name: 'Add a note' }).press('Enter');
  const first = notes.getByRole('textbox', { name: 'Note 1' });
  await expect(first).toBeFocused();
  await page.keyboard.type('Keeps two days.');
  await notes.getByRole('button', { name: 'Add a note' }).press('Enter');
  await expect(notes.getByRole('textbox', { name: 'Note 2' })).toBeFocused();
  await page.keyboard.type('Use tart apples.');
  // Alt+Up moves the note it is in, and focus goes with it.
  await page.keyboard.press('Alt+ArrowUp');
  await expect(notes.getByRole('textbox', { name: 'Note 1' })).toHaveValue('Use tart apples.');
  await expect(notes.getByRole('textbox', { name: 'Note 1' })).toBeFocused();

  // Nutrition is closed on a recipe that has none; opening it is one press.
  const summary = page.getByText('Enter it per serving');
  await summary.focus();
  await page.keyboard.press('Enter');
  await page.getByRole('textbox', { name: 'Serving size' }).fill('1 slice');
  await page.getByRole('textbox', { name: 'Calories' }).fill('410.5');
  await page.getByRole('textbox', { name: 'Sodium (mg)' }).fill('230');
  await expect(status(page)).toHaveText('Saved');

  const saved = api.recipes.get(PIE_ID)!;
  expect(saved['equipment']).toEqual(['9-inch pie dish', 'Rolling pin']);
  expect(saved['notes']).toEqual(['Use tart apples.', 'Keeps two days.']);
  expect(saved['nutrition']).toMatchObject({
    servingSize: '1 slice',
    calories: 410.5,
    sodiumMilligrams: 230,
    fatGrams: null,
  });

  await page.reload();
  await expect(page.getByRole('textbox', { name: 'Calories' })).toHaveValue('410.5');
  await expect(
    page.getByRole('group', { name: 'Notes' }).getByRole('textbox', { name: 'Note 2' }),
  ).toHaveValue('Keeps two days.');
});

test('marks an amount it cannot read, and saves nothing until it can', async ({ page }) => {
  const api = await standIn(page);
  await page.goto(`${LIBRARY}/${PIE_ID}`);
  await page.getByText('Enter it per serving').click();
  const sugar = page.getByRole('textbox', { name: 'Sugar (g)' });
  await sugar.fill('about 4');
  await expect(sugar).toHaveAccessibleDescription(/Enter a number, like 12 or 4\.5\./);
  await expect(sugar).toHaveAttribute('aria-invalid', 'true');
  expect(api.saves).toHaveLength(0);
  await sugar.fill('4');
  await expect(status(page)).toHaveText('Saved');
  expect(api.recipes.get(PIE_ID)?.['nutrition']).toMatchObject({ sugarGrams: 4 });
});

for (const mode of ['light', 'dark'] as const) {
  test(`equipment, notes, and nutrition have no accessibility violations in ${mode} mode`, async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme: mode });
    const api = await standIn(page);
    api.changeElsewhere(PIE_ID, {
      equipment: ['9-inch pie dish'],
      notes: ['Keeps two days.', 'Use tart apples.'],
      nutrition: { servingSize: '1 slice', calories: 410.5 },
    });
    await page.goto(`${LIBRARY}/${PIE_ID}`);
    await expect(page.getByRole('textbox', { name: 'Calories' })).toHaveValue('410.5');
    await page.getByRole('textbox', { name: 'Protein (g)' }).fill('lots');
    await expect(page.getByText('Enter a number, like 12 or 4.5.')).toBeVisible();
    expect(await violations(page)).toEqual([]);
  });
}

test.describe('on a phone', () => {
  test.skip(({ browserName }) => browserName !== 'chromium', 'Device emulation is Chromium-only.');
  test.use(PHONE);

  test('gives each line the whole width, its buttons beneath, and every control fits a finger', async ({
    page,
  }) => {
    const api = await standIn(page);
    withParts(api);
    await page.goto(`${LIBRARY}/${PIE_ID}`);
    await expect(status(page)).toHaveText('Saved');
    expect(await phoneProblems(page)).toEqual([]);

    const line = page.getByRole('textbox', { name: 'Ingredient 1', exact: true });
    const up = page.getByRole('button', { name: 'Move ingredient 1 down' });
    const lineBox = (await line.boundingBox())!;
    const upBox = (await up.boundingBox())!;
    expect(upBox.y).toBeGreaterThan(lineBox.y + lineBox.height - 1);
    expect(lineBox.width).toBeGreaterThan(220);

    const ingredients = page.locator('ppa-recipe-parts').filter({
      has: page.getByRole('heading', { level: 2, name: 'Ingredients' }),
    });
    await ingredients.getByRole('button', { name: 'Paste a list' }).tap();
    const dialog = page.getByRole('dialog', { name: 'Paste ingredients' });
    await dialog.getByRole('textbox', { name: 'Your ingredients' }).fill('2 cups flour\n1 egg');
    await dialog.getByRole('button', { name: 'Read the list' }).tap();
    await expect(dialog.getByRole('heading', { name: 'Check what we read' })).toBeVisible();
    expect(await phoneProblems(page)).toEqual([]);
  });
});
