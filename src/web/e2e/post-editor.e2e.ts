import AxeBuilder from '@axe-core/playwright';
import { expect, Page, Route, test } from '@playwright/test';
import { PHONE, phoneProblems } from './phone';

/*
 * The post editor in a browser (PP5.8 to PP5.11, POST-003, POST-004, PNFR-007), with the gateway and the API stood in
 * for at the network: writing a new post by keyboard from the posts list, its blocks added from the Insert menu (a tip
 * box, a recipe card picked from the site's recipes, a video, and the photo library's honest empty state), every pause
 * saved, nothing lost to a lost connection and a reload, the unsaved-changes question, and axe with contrast on in both
 * modes. What the server keeps and refuses is proven in its own tests; here only what the screen sends and shows.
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
const POST_ID = '5d1c9e2a-7b3f-4c6d-8e9f-0a1b2c3d4e5f';
const RECIPE_ID = '7c9e6679-7425-40de-944b-e07fc1f90ae7';
/** The blog's other people (PP5.19): one who has set a name, one who has not. */
const SAM = '3c2d1e0f-9a8b-4c7d-8e6f-5a4b3c2d1e0f';
const NAMELESS = '1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d';
const WRITERS = [
  { id: NAMELESS, name: null },
  { id: SAM, name: 'Sam Crumb' },
  { id: VIEW.accountId, name: 'Robin Baker' },
];

type Post = Record<string, unknown> & { id: string; version: string };

interface Doc {
  readonly type: string;
  readonly attrs?: Record<string, unknown>;
  readonly content?: readonly Doc[];
  readonly text?: string;
}

async function standIn(page: Page) {
  const posts = new Map<string, Post>();
  const saves: { method: string; key: string | null; body: Record<string, unknown> }[] = [];
  const state = { offline: false, versions: 0 };
  const json = (route: Route, status: number, body?: unknown) =>
    route.fulfill({
      status,
      contentType: status >= 400 ? 'application/problem+json' : 'application/json',
      body: body === undefined ? '' : JSON.stringify(body),
    });
  const detail = (id: string, content: Record<string, unknown>): Post => {
    state.versions += 1;
    const named = (ids: unknown) =>
      ((ids as string[] | undefined) ?? []).map((term) => ({ id: term, name: term, slug: term }));
    // The byline the save sent, named as the API names it (PP5.19); a post made with none is its maker's (PP5.6).
    const authorId = (content['authorId'] as string | null) ?? VIEW.accountId;
    return {
      id,
      version: `v${state.versions}`,
      title: content['title'],
      slug: content['slug'] ?? 'apple-pie',
      excerpt: content['excerpt'] ?? null,
      body: content['body'],
      authorId,
      authorName: WRITERS.find((writer) => writer.id === authorId)?.name ?? null,
      seoTitle: content['seoTitle'] ?? null,
      metaDescription: content['metaDescription'] ?? null,
      canonicalUrl: content['canonicalUrl'] ?? null,
      featuredImage: content['featuredImage'] ?? null,
      pinnableImage: content['pinnableImage'] ?? null,
      status: 'draft',
      scheduledAt: null,
      firstPublishedAt: null,
      updatedOn: null,
      deletedAt: null,
      review: 'none',
      reviewNote: null,
      reviewChangedAt: null,
      categories: named(content['categoryIds']),
      tags: named(content['tagIds']),
      createdAt: '2026-11-27T10:00:00Z',
      updatedAt: '2026-11-27T10:00:00Z',
      revision: {
        id: `r${state.versions}`,
        number: state.versions,
        at: '2026-11-27T10:00:00Z',
        outcome: 'created',
      },
    };
  };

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
    if (path === 'sites/apple-pie/categories' || path === 'sites/apple-pie/tags') {
      return json(route, 200, { items: [], nextCursor: null });
    }
    if (path === 'sites/apple-pie/media' && method === 'GET') {
      // The photo library (PP6.9): none ready yet, so the photo dialog says so.
      return json(route, 200, { items: [], nextCursor: null });
    }
    if (path === 'sites/apple-pie/post-authors') {
      // One page, unsorted, as the route gives them: the screen sorts for the reader.
      return json(route, 200, { items: WRITERS, nextCursor: null });
    }
    if (path === 'sites/apple-pie/recipes' && method === 'GET') {
      return json(route, 200, {
        items: [
          {
            id: RECIPE_ID,
            title: 'Apple pie',
            updatedAt: '2026-11-14T18:30:00Z',
            archivedAt: null,
            canEdit: true,
          },
        ],
        nextCursor: null,
      });
    }
    if (path === `sites/apple-pie/recipes/${RECIPE_ID}`) {
      return json(route, 404, { status: 404, code: 'recipe-not-found', title: 'No.' });
    }
    if (path === 'sites/apple-pie/posts' && method === 'GET') {
      const items = [...posts.values()].map((post) => {
        const summary: Record<string, unknown> = { ...post };
        for (const field of [
          'body',
          'seoTitle',
          'metaDescription',
          'canonicalUrl',
          'categories',
          'tags',
          'revision',
        ]) {
          delete summary[field];
        }
        return summary;
      });
      return json(route, 200, { items, nextCursor: null });
    }
    // Offline here means a save gets no answer; the page itself, and the post, still load.
    if (state.offline && method !== 'GET') {
      return route.abort('internetdisconnected');
    }
    if (path === 'sites/apple-pie/posts' && method === 'POST') {
      const body = request.postDataJSON() as Record<string, unknown>;
      saves.push({ method, key: request.headers()['idempotency-key'] ?? null, body });
      const post = detail(POST_ID, body);
      posts.set(POST_ID, post);
      return json(route, 201, post);
    }
    const one = /^sites\/apple-pie\/posts\/([0-9a-f-]+)$/.exec(path);
    if (one && method === 'GET') {
      const post = posts.get(one[1]);
      return post
        ? json(route, 200, { ...post, revision: null })
        : json(route, 404, { status: 404, code: 'post-not-found', title: 'No.' });
    }
    if (one && method === 'PUT') {
      const body = request.postDataJSON() as { version: string; content: Record<string, unknown> };
      saves.push({ method, key: request.headers()['idempotency-key'] ?? null, body });
      const post = detail(one[1], body.content);
      posts.set(one[1], post);
      return json(route, 200, post);
    }
    return json(route, 404, { status: 404, code: 'not-found', title: 'Not found.' });
  });
  return { posts, saves, state };
}

/** The body the last save sent. */
function lastBody(saves: { body: Record<string, unknown> }[]): readonly Doc[] {
  const last = saves.at(-1)?.body;
  const content = (last?.['content'] ?? last) as { body?: { doc: Doc } } | undefined;
  return content?.body?.doc.content ?? [];
}

async function chooseFromInsert(page: Page, item: string) {
  await page.getByRole('button', { name: 'Insert' }).click();
  await page.getByRole('button', { name: item, exact: true }).click();
}

test('writes a new post with a tip box, a recipe card, and a video, saving every pause', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto('/dashboard/sites/apple-pie/posts');
  await expect(page.getByRole('heading', { level: 1, name: 'Posts' })).toBeVisible();
  await expect(page.getByText('Nothing here yet')).toBeVisible();
  await page.getByRole('link', { name: 'New post' }).first().click();

  await expect(page.getByRole('heading', { level: 1, name: 'New post' })).toBeVisible();
  await page.getByRole('textbox', { name: 'Title', exact: true }).fill('Apple pie');
  await expect(page).toHaveURL(new RegExp(`/posts/${POST_ID}$`));
  await expect(page.getByRole('textbox', { name: /^Address/ })).toHaveValue('apple-pie');
  await expect(
    page.getByText('Once it is published, readers find it at apple-pie.pantrypress.app/apple-pie/'),
  ).toBeVisible();

  const box = page.getByRole('textbox', { name: 'Post' });
  await box.click();
  await page.keyboard.type('Chill the dough twice.');
  await chooseFromInsert(page, 'Tip box');
  await expect(box.locator('[data-callout="tip"]')).toContainText('Chill the dough twice.');

  await chooseFromInsert(page, 'Recipe card');
  const recipes = page.getByRole('dialog', { name: 'Add a recipe card' });
  await recipes.getByRole('radio', { name: 'Apple pie' }).check();
  await recipes.getByRole('button', { name: 'Add card' }).click();
  await expect(recipes).toBeHidden();
  await expect(box.locator('[data-block="recipeCard"]')).toContainText('Apple pie');

  await chooseFromInsert(page, 'Video');
  const video = page.getByRole('dialog', { name: 'Add a video' });
  await video.getByLabel('Video address').fill('https://vimeo.com/76979871');
  await page.keyboard.press('Enter');
  await expect(video).toBeHidden();

  await chooseFromInsert(page, 'Photo');
  const photo = page.getByRole('dialog', { name: 'Add a photo' });
  await expect(photo.getByText('No photos ready yet')).toBeVisible();
  await page.keyboard.press('Escape');

  await expect(page.locator('pp-save-status')).toContainText('Saved');
  await expect
    .poll(() => lastBody(api.saves).map((block) => block.type))
    .toEqual(['callout', 'recipeCard', 'video', 'paragraph']);
  expect(lastBody(api.saves)[1].attrs).toEqual({ recipeId: RECIPE_ID });
  expect(lastBody(api.saves)[2].attrs).toEqual({ provider: 'vimeo', videoId: '76979871' });
  expect(new Set(api.saves.map((save) => save.key)).size).toBe(api.saves.length);
});

test('keeps what was typed through a lost connection and a reload, then saves it', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto('/dashboard/sites/apple-pie/posts/new');
  await page.getByRole('textbox', { name: 'Title', exact: true }).fill('Apple pie');
  await expect(page).toHaveURL(new RegExp(`/posts/${POST_ID}$`));
  await expect(page.locator('pp-save-status')).toContainText('Saved');

  api.state.offline = true;
  await page.getByRole('textbox', { name: /^Excerpt/ }).fill('Typed with no connection.');
  await expect(page.locator('pp-save-status')).toContainText('kept on this device');
  page.once('dialog', (dialog) => void dialog.accept());
  await page.reload();
  await expect(page.getByRole('textbox', { name: /^Excerpt/ })).toHaveValue(
    'Typed with no connection.',
  );

  api.state.offline = false;
  await page.evaluate(() => window.dispatchEvent(new Event('online')));
  await expect
    .poll(
      () => (api.saves.at(-1)?.body['content'] as Record<string, unknown> | undefined)?.['excerpt'],
    )
    .toBe('Typed with no connection.');
});

test('asks before leaving with a change not saved, and stays by default', async ({ page }) => {
  const api = await standIn(page);
  await page.goto('/dashboard/sites/apple-pie/posts/new');
  await page.getByRole('textbox', { name: 'Title', exact: true }).fill('Apple pie');
  await expect(page.locator('pp-save-status')).toContainText('Saved');

  api.state.offline = true;
  await page.getByRole('textbox', { name: /^Excerpt/ }).fill('Not saved yet.');
  await page.getByRole('link', { name: 'All posts' }).click();
  const question = page.getByRole('alertdialog', { name: "Your latest changes aren't saved yet" });
  await expect(question).toBeVisible({ timeout: 10_000 });
  await expect(question.getByRole('button', { name: 'Stay on this page' })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(question).toBeHidden();
  await expect(page).toHaveURL(new RegExp(`/posts/${POST_ID}$`));

  await page.getByRole('link', { name: 'All posts' }).click();
  await question.getByRole('button', { name: 'Leave anyway' }).click({ timeout: 10_000 });
  await expect(page.getByRole('heading', { level: 1, name: 'Posts' })).toBeVisible();
});

test('chooses who the post is by, by keyboard, and saves it (PP5.20)', async ({ page }) => {
  const api = await standIn(page);
  await page.goto('/dashboard/sites/apple-pie/posts/new');

  // Nothing to choose before the post exists: its maker is its writer, and the screen says so.
  await expect(page.getByText('Written by you.')).toBeVisible();
  await expect(page.getByRole('combobox', { name: 'Writer' })).toBeHidden();
  await page.getByRole('textbox', { name: 'Title', exact: true }).fill('Apple pie');
  await expect(page).toHaveURL(new RegExp(`/posts/${POST_ID}$`));
  await expect(page.locator('pp-save-status')).toContainText('Saved');

  // Saved, so the picker is there, open on the person who made it.
  const writer = page.getByRole('combobox', { name: 'Writer' });
  await expect(writer).toBeVisible();
  await expect(writer).toHaveValue(VIEW.accountId);
  await expect(writer.locator('option')).toHaveText([
    'Robin Baker (you)',
    'Sam Crumb',
    'Someone with no name yet',
  ]);

  // Reached by keyboard in the sidebar's order: the excerpt, the post's two images (PP6.9), then the writer.
  await page.getByRole('textbox', { name: /^Excerpt/ }).focus();
  await page.keyboard.press('Tab');
  await expect(page.getByRole('button', { name: 'Choose featured image' })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(page.getByRole('button', { name: 'Choose Pinterest image' })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(writer).toBeFocused();
  // Chosen as a browser's own list is chosen from (`selectOption` is the engine's choice, not a key press).
  await writer.selectOption({ label: 'Sam Crumb' });
  await expect
    .poll(
      () =>
        (api.saves.at(-1)?.body['content'] as Record<string, unknown> | undefined)?.['authorId'],
    )
    .toBe(SAM);
  await expect(page.locator('pp-save-status')).toContainText('Saved');
  await expect(writer).toHaveValue(SAM);

  // A name is its writer's own, so the way to change your own is a link to Your name.
  await expect(page.getByRole('link', { name: 'Change yours' })).toHaveAttribute(
    'href',
    '/dashboard/account',
  );

  // It is on the post after a reload, named by the account's name and never by an address.
  await page.reload();
  await expect(page.getByRole('combobox', { name: 'Writer' })).toHaveValue(SAM);
  await expect(page.getByText('cook@example.test')).toBeHidden();
});

test.describe('axe, contrast included', () => {
  for (const mode of ['light', 'dark'] as const) {
    test(`passes on the post editor in ${mode} mode`, async ({ page }) => {
      await standIn(page);
      await page.emulateMedia({ colorScheme: mode });
      await page.goto('/dashboard/sites/apple-pie/posts/new');
      await page.getByRole('textbox', { name: 'Title', exact: true }).fill('Apple pie');
      await expect(page.locator('pp-save-status')).toContainText('Saved');
      const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
      expect(
        results.violations.map(
          (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
        ),
      ).toEqual([]);
    });
  }
});

test.describe('on a phone', () => {
  test.skip(({ browserName }) => browserName !== 'chromium', 'Device emulation is Chromium-only.');
  test.use(PHONE);

  test('formats from a Format menu, keeps the row in reach, and every control fits a finger', async ({
    page,
  }) => {
    const api = await standIn(page);
    await page.goto('/dashboard/sites/apple-pie/posts');
    await expect(page.getByRole('heading', { level: 1, name: 'Posts' })).toBeVisible();
    expect(await phoneProblems(page)).toEqual([]);
    await page.getByRole('link', { name: 'New post' }).first().tap();
    await expect(page.getByRole('heading', { level: 1, name: 'New post' })).toBeVisible();
    await page.getByRole('textbox', { name: 'Title', exact: true }).fill('Apple pie');
    await expect(page).toHaveURL(new RegExp(`/posts/${POST_ID}$`));
    expect(await phoneProblems(page)).toEqual([]);

    // The formatting is a Format menu, not a row of buttons; Undo and Redo stay in reach. The hint speaks of taps.
    await expect(page.getByRole('toolbar', { name: 'Formatting' })).toHaveCount(0);
    await expect(page.getByRole('toolbar', { name: 'Undo and redo' })).toBeVisible();
    await expect(page.getByText('tap it, and its own button appears beside Insert')).toBeVisible();
    await expect(page.getByText('Alt+F10 goes to the formatting buttons')).toBeHidden();

    // Bold from the menu: the words stay selected and the box keeps focus, so the keyboard stays up.
    const box = page.getByRole('textbox', { name: 'Post' });
    await box.tap();
    await page.keyboard.type('Chill the dough');
    await page.keyboard.press('Shift+Home');
    const format = page.getByRole('button', { name: 'Format' });
    await format.tap();
    const bold = page.getByRole('button', { name: 'Bold' });
    await expect(bold).toHaveAttribute('aria-pressed', 'false');
    expect(await phoneProblems(page)).toEqual([]);
    await bold.tap();
    await expect(box.locator('strong')).toHaveText('Chill the dough');
    await expect(box).toBeFocused();
    await format.tap();
    await expect(bold).toHaveAttribute('aria-pressed', 'true');
    await page.getByRole('button', { name: 'Heading', exact: true }).tap();
    await expect(box.locator('h2')).toHaveText('Chill the dough');
    await expect.poll(() => lastBody(api.saves).map((block) => block.type)).toEqual(['heading']);

    // Insert opens toward the screen, never past its edge.
    await box.press('End');
    await page.keyboard.press('Enter');
    await page.getByRole('button', { name: 'Insert' }).tap();
    await expect(page.getByRole('button', { name: 'Recipe card', exact: true })).toBeVisible();
    expect(await phoneProblems(page)).toEqual([]);
    await page.getByRole('button', { name: 'Recipe card', exact: true }).tap();
    const recipes = page.getByRole('dialog', { name: 'Add a recipe card' });
    await recipes.getByRole('radio', { name: 'Apple pie' }).check();
    expect(await phoneProblems(page)).toEqual([]);
    await recipes.getByRole('button', { name: 'Add card' }).tap();
    await expect(recipes).toBeHidden();

    // A tap on a card is how a finger chooses it; its own button then appears.
    await box.locator('[data-block="recipeCard"]').tap();
    await expect(page.getByRole('button', { name: 'Change recipe card' })).toBeVisible();

    // Scrolled down a long post, the row stays at the top of the screen.
    const row = page.locator('ppa-block-editor-toolbar');
    await box.evaluate((surface) => (surface.style.minHeight = '3000px'));
    await page.mouse.wheel(0, 1200);
    await expect
      .poll(() => row.evaluate((bar) => Math.round(bar.getBoundingClientRect().top)))
      .toBeLessThan(10);
  });
});
