import AxeBuilder from '@axe-core/playwright';
import { expect, Page, Route, test } from '@playwright/test';
import { PHONE, phoneProblems } from './phone';

/*
 * A post's history in a browser (PP5.12, POST-003), with the gateway and the API stood in for at the network: opening
 * the editor's History, choosing an earlier version by keyboard, seeing what differs from the post as it is now, putting
 * it back after a question whose default is to cancel, the editor carrying on from the answer, and Undo. Axe with
 * contrast on in both modes, and the drawer on a phone. What the server keeps and refuses is proven in its own tests;
 * here only what the screen sends and shows.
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
  role: 'author',
  host: 'apple-pie.pantrypress.app',
  tagline: '',
  timeZone: 'America/Chicago',
  reviewRequired: false,
  locale: 'en-US',
  createdAt: '2026-10-01T12:00:00Z',
};
const POST_ID = '5d1c9e2a-7b3f-4c6d-8e9f-0a1b2c3d4e5f';
const EDITOR = `/dashboard/sites/apple-pie/posts/${POST_ID}`;

const paragraph = (text: string) => ({ type: 'paragraph', content: [{ type: 'text', text }] });

interface Words {
  readonly title: string;
  readonly excerpt: string | null;
  readonly body: readonly string[];
}

const NOW_WORDS: Words = {
  title: 'Apple pie',
  excerpt: 'A deep-dish pie.',
  body: ['Preheat the oven.', 'Bake for fifty minutes.'],
};
const OLD_WORDS: Words = {
  title: 'Apple tart',
  excerpt: 'A deep-dish pie.',
  body: ['Preheat the oven.', 'Bake for an hour.'],
};

async function standIn(page: Page) {
  const state = { version: 1, words: NOW_WORDS };
  const versions: { id: string; number: number; at: string; words: Words }[] = [
    { id: 'r2', number: 2, at: new Date(Date.now() - 600_000).toISOString(), words: NOW_WORDS },
    { id: 'r1', number: 1, at: new Date(Date.now() - 3_600_000).toISOString(), words: OLD_WORDS },
  ];
  const restores: { revision: string; version: string; key: string | null }[] = [];
  const saves: { version: string }[] = [];
  const json = (route: Route, status: number, body?: unknown) =>
    route.fulfill({
      status,
      contentType: status >= 400 ? 'application/problem+json' : 'application/json',
      body: body === undefined ? '' : JSON.stringify(body),
    });
  const detail = () => ({
    id: POST_ID,
    version: `v${state.version}`,
    title: state.words.title,
    slug: 'apple-pie',
    excerpt: state.words.excerpt,
    body: { version: 1, doc: { type: 'doc', content: state.words.body.map(paragraph) } },
    authorId: VIEW.accountId,
    authorName: 'Robin Baker',
    seoTitle: null,
    metaDescription: null,
    canonicalUrl: null,
    featuredImage: null,
    pinnableImage: null,
    status: 'draft',
    scheduledAt: null,
    firstPublishedAt: null,
    updatedOn: null,
    deletedAt: null,
    review: 'none',
    reviewNote: null,
    reviewChangedAt: null,
    categories: [],
    tags: [],
    createdAt: '2026-11-27T10:00:00Z',
    updatedAt: '2026-11-27T10:00:00Z',
    revision: null,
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
    if (path === 'sites/apple-pie/categories' || path === 'sites/apple-pie/tags') {
      return json(route, 200, { items: [], nextCursor: null });
    }
    if (path === `sites/apple-pie/posts/${POST_ID}` && method === 'GET') {
      return json(route, 200, detail());
    }
    if (path === `sites/apple-pie/posts/${POST_ID}` && method === 'PUT') {
      // A save holds what it was sent, so the answer matches the form and nothing is sent again.
      const body = request.postDataJSON() as {
        version: string;
        content: {
          title: string;
          excerpt: string | null;
          body: { doc: { content: { content?: { text: string }[] }[] } };
        };
      };
      saves.push({ version: body.version });
      state.version += 1;
      state.words = {
        title: body.content.title,
        excerpt: body.content.excerpt,
        body: body.content.body.doc.content.map((block) => block.content?.[0]?.text ?? ''),
      };
      return json(route, 200, detail());
    }
    if (path === `sites/apple-pie/posts/${POST_ID}/revisions`) {
      return json(route, 200, {
        items: versions.map(({ id, number, at }) => ({ id, number, kind: 'draft', at })),
        nextCursor: null,
      });
    }
    if (path === `sites/apple-pie/posts/${POST_ID}/revisions/compare`) {
      const from = versions.find((v) => v.id === url.searchParams.get('from'));
      if (from === undefined) {
        return json(route, 404, { status: 404, code: 'post-revision-not-found', title: 'No.' });
      }
      const length = Math.max(from.words.body.length, state.words.body.length);
      const blocks = [];
      for (let i = 0; i < length; i++) {
        const [was, is] = [from.words.body[i], state.words.body[i]];
        if (was === is) {
          blocks.push({ kind: 'unchanged', block: paragraph(is), fromIndex: i, toIndex: i });
        } else {
          blocks.push({ kind: 'removed', block: paragraph(was), fromIndex: i, toIndex: null });
          blocks.push({ kind: 'added', block: paragraph(is), fromIndex: null, toIndex: i });
        }
      }
      return json(route, 200, {
        from: { revision: from.id, number: from.number, at: from.at },
        to: { revision: null, number: null, at: new Date().toISOString() },
        fields: [
          {
            field: 'title',
            from: from.words.title,
            to: state.words.title,
            changed: from.words.title !== state.words.title,
          },
          { field: 'slug', from: 'apple-pie', to: 'apple-pie', changed: false },
        ],
        blocks,
      });
    }
    const restore = /^sites\/apple-pie\/posts\/[0-9a-f-]+\/revisions\/([^/]+)\/restore$/.exec(path);
    if (restore && method === 'POST') {
      const body = request.postDataJSON() as { version: string };
      restores.push({
        revision: restore[1],
        version: body.version,
        key: request.headers()['idempotency-key'] ?? null,
      });
      const chosen = versions.find((v) => v.id === restore[1])!;
      const kept = {
        id: `r${versions.length + 1}`,
        number: versions.length + 1,
        at: new Date().toISOString(),
        words: state.words,
      };
      const back = {
        id: `r${versions.length + 2}`,
        number: versions.length + 2,
        at: new Date().toISOString(),
        words: chosen.words,
      };
      versions.unshift(back, kept);
      state.words = chosen.words;
      state.version += 1;
      return json(route, 200, {
        current: detail(),
        changed: true,
        revision: back.id,
        number: back.number,
        at: back.at,
        kept: kept.id,
      });
    }
    return json(route, 404, { status: 404, code: 'not-found', title: 'Not found.' });
  });
  return { restores, saves, state };
}

async function compareTheFirstVersion(page: Page) {
  await page.getByRole('button', { name: 'History' }).click();
  const drawer = page.getByRole('dialog', { name: 'History' });
  await expect(drawer.getByRole('button', { name: /^Version 1 / })).toBeVisible();
  await drawer.getByRole('button', { name: /^Version 1 / }).click();
  await expect(drawer.getByRole('heading', { name: /^Version 1, / })).toBeFocused();
  return drawer;
}

test('puts an earlier version back by keyboard, carries on from it, and undoes it', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto(EDITOR);
  await expect(page.getByRole('heading', { level: 1, name: 'Apple pie' })).toBeVisible();

  // History by keyboard: the button, then the version, each with Enter.
  await page.getByRole('button', { name: 'History' }).focus();
  await page.keyboard.press('Enter');
  const drawer = page.getByRole('dialog', { name: 'History' });
  const first = drawer.getByRole('button', { name: /^Version 1 / });
  await first.focus();
  await page.keyboard.press('Enter');
  await expect(drawer.getByRole('heading', { name: /^Version 1, / })).toBeFocused();

  // What differs from now: the title both ways, and the edited step as one change.
  await expect(drawer.getByText('Apple tart')).toBeVisible();
  await expect(drawer.locator('[data-kind="changed"]')).toContainText('Bake for an hour.');
  await expect(drawer.locator('[data-kind="changed"]')).toContainText('Bake for fifty minutes.');
  await expect(drawer.getByText('1 part unchanged')).toBeVisible();

  await drawer.getByRole('button', { name: 'Use this version' }).click();
  const question = page.getByRole('alertdialog', { name: 'Use this version?' });
  await expect(question.getByRole('button', { name: 'Cancel' })).toBeFocused();
  await expect(question).toContainText('What it says now is kept as a version');
  await question.getByRole('button', { name: 'Use this version' }).click();

  await expect(question).toBeHidden();
  await expect(drawer).toBeHidden();
  // Focus comes home to History, where the person started.
  await expect(page.getByRole('button', { name: 'History', exact: true })).toBeFocused();
  await expect(page.getByRole('textbox', { name: 'Title', exact: true })).toHaveValue('Apple tart');
  await expect(page.getByRole('textbox', { name: 'Post' })).toContainText('Bake for an hour.');
  expect(api.restores).toEqual([
    { revision: 'r1', version: 'v1', key: expect.stringMatching(/^post-restore-/) },
  ]);

  // Undo puts back the words the restore replaced, which history kept.
  const undo = page.locator('pp-toast-region').getByRole('button', { name: 'Undo' });
  await undo.click();
  await expect(page.getByRole('textbox', { name: 'Title', exact: true })).toHaveValue('Apple pie');
  expect(api.restores.at(-1)).toEqual(expect.objectContaining({ revision: 'r3', version: 'v2' }));

  // The next edit is saved at the version the last answer gave, never one it replaced.
  await page.getByRole('textbox', { name: /^Excerpt/ }).fill('A pie, again.');
  await expect.poll(() => api.saves.at(-1)?.version).toBe('v3');
});

test('takes the Undo away once the post is written on again', async ({ page }) => {
  await standIn(page);
  await page.goto(EDITOR);
  const drawer = await compareTheFirstVersion(page);
  await drawer.getByRole('button', { name: 'Use this version' }).click();
  await page
    .getByRole('alertdialog', { name: 'Use this version?' })
    .getByRole('button', { name: 'Use this version' })
    .click();
  const undo = page.locator('pp-toast-region').getByRole('button', { name: 'Undo' });
  await expect(undo).toBeVisible();

  // Undoing now would overwrite what was written since, so the offer goes.
  await page.getByRole('textbox', { name: /^Excerpt/ }).fill('Written after.');

  await expect(undo).toHaveCount(0);
});

test('Escape leaves the question with nothing put back', async ({ page }) => {
  const api = await standIn(page);
  await page.goto(EDITOR);
  const drawer = await compareTheFirstVersion(page);
  // By keyboard: WebKit, like Safari, never focuses a button a mouse presses, so focus has nowhere to come back to.
  await drawer.getByRole('button', { name: 'Use this version' }).focus();
  await page.keyboard.press('Enter');
  const question = page.getByRole('alertdialog', { name: 'Use this version?' });
  await expect(question).toBeVisible();

  await page.keyboard.press('Escape');

  await expect(question).toBeHidden();
  await expect(drawer).toBeVisible();
  await expect(drawer.getByRole('button', { name: 'Use this version' })).toBeFocused();
  expect(api.restores).toEqual([]);
  await expect(page.getByRole('textbox', { name: 'Title', exact: true })).toHaveValue('Apple pie');
});

test.describe('axe, contrast included', () => {
  for (const mode of ['light', 'dark'] as const) {
    test(`passes on history and a comparison in ${mode} mode`, async ({ page }) => {
      await standIn(page);
      await page.emulateMedia({ colorScheme: mode });
      await page.goto(EDITOR);
      await page.getByRole('button', { name: 'History' }).click();
      const drawer = page.getByRole('dialog', { name: 'History' });
      await expect(drawer.getByRole('button', { name: /^Version 1 / })).toBeVisible();
      const check = async () =>
        (await new AxeBuilder({ page }).withTags(WCAG).analyze()).violations.map(
          (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
        );
      expect(await check()).toEqual([]);

      await drawer.getByRole('button', { name: /^Version 1 / }).click();
      await expect(drawer.locator('[data-kind="changed"]')).toBeVisible();
      await drawer.getByText('1 part unchanged').click();
      expect(await check()).toEqual([]);

      // The question, over the drawer.
      await drawer.getByRole('button', { name: 'Use this version' }).click();
      await expect(page.getByRole('alertdialog', { name: 'Use this version?' })).toBeVisible();
      expect(await check()).toEqual([]);
    });
  }
});

test.describe('on a phone', () => {
  test.skip(({ browserName }) => browserName !== 'chromium', 'Device emulation is Chromium-only.');
  test.use(PHONE);

  test('history fits the screen, and every control fits a finger', async ({ page }) => {
    await standIn(page);
    await page.goto(EDITOR);
    await page.getByRole('button', { name: 'History' }).tap();
    const drawer = page.getByRole('dialog', { name: 'History' });
    await expect(drawer.getByRole('button', { name: /^Version 1 / })).toBeVisible();
    expect(await phoneProblems(page)).toEqual([]);

    await drawer.getByRole('button', { name: /^Version 1 / }).tap();
    await expect(drawer.locator('[data-kind="changed"]')).toBeVisible();
    expect(await phoneProblems(page)).toEqual([]);
  });
});
