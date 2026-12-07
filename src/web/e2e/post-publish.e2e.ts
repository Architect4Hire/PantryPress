import AxeBuilder from '@axe-core/playwright';
import { expect, Page, Route, test } from '@playwright/test';
import { PHONE, phoneProblems } from './phone';

/*
 * Publishing a post in a browser (PP5.18; POST-005, POST-006, POST-010, BIZ-001), with the gateway and the API stood in
 * for at the network: the panel saves first, lists what must be fixed and takes the person to it, publishes by keyboard,
 * sets a time and cancels it, an Author submits and a reviewer sends the post back, and the queue. Axe with contrast on
 * in both modes, and the panel on a phone. What the server decides and refuses is proven in its own tests; here only what
 * the screen sends and shows.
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
/** The blog's other writer (PP5.19), for the byline the readiness check asks for (PP5.20). */
const SAM = '3c2d1e0f-9a8b-4c7d-8e6f-5a4b3c2d1e0f';
const WRITERS = [
  { id: SAM, name: 'Sam Crumb' },
  { id: VIEW.accountId, name: 'Robin Baker' },
];
const EDITOR = `/dashboard/sites/apple-pie/posts/${POST_ID}`;
const ACTION =
  /^sites\/apple-pie\/posts\/[0-9a-f-]+\/(publish|unpublish|approve|schedule|unschedule|submit|return)$/;

const paragraph = (text: string) => ({ type: 'paragraph', content: [{ type: 'text', text }] });

interface Content {
  title: string;
  authorId: string | null;
  metaDescription: string | null;
  body: { doc: { content: { content?: { text: string }[] }[] } };
}

/** A post the API would answer with: a draft whose description still holds a template's placeholder. */
function startingPost(changes: Record<string, unknown> = {}) {
  return {
    id: POST_ID,
    version: 'v1',
    title: 'Apple pie',
    slug: 'apple-pie',
    excerpt: null,
    body: {
      version: 1,
      doc: { type: 'doc', content: [paragraph('Preheat the oven.'), paragraph('Add [[fruit]].')] },
    },
    authorId: VIEW.accountId,
    authorName: 'Robin Baker',
    seoTitle: null,
    metaDescription: 'A pie from [[town]].',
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
    ...changes,
  };
}

interface Asked {
  readonly action: string;
  readonly body: Record<string, unknown>;
  readonly key: string | null;
}

async function standIn(
  page: Page,
  options: { post?: Record<string, unknown>; site?: Record<string, unknown> } = {},
) {
  let post: Record<string, unknown> = startingPost(options.post);
  let version = 1;
  const site = { ...APPLE, ...options.site };
  const order: string[] = [];
  const asked: Asked[] = [];
  const listed: (string | null)[] = [];
  const json = (route: Route, status: number, body?: unknown) =>
    route.fulfill({
      status,
      contentType: status >= 400 ? 'application/problem+json' : 'application/json',
      body: body === undefined ? '' : JSON.stringify(body),
    });
  const move = (changes: Record<string, unknown>) => {
    version += 1;
    post = { ...post, ...changes, version: `v${version}` };
    return post;
  };
  // What the readiness check finds (PP5.13): a template placeholder blocks, wherever it is.
  const items = () => {
    const found: Record<string, unknown>[] = [];
    const placeholder = (path: string) => ({
      code: 'placeholder-left',
      severity: 'blocking',
      message: 'A template placeholder is still here.',
      path,
      recipeId: null,
      recipeIssue: null,
    });
    if (String(post['metaDescription'] ?? '').includes('[[')) {
      found.push(placeholder('metaDescription'));
    }
    const blocks = (post['body'] as Content['body']).doc.content;
    blocks.forEach((block, index) => {
      if (block.content?.some((run) => run.text.includes('[['))) {
        found.push(placeholder(`body.doc.content[${index}]`));
      }
    });
    if (post['authorId'] === null) {
      found.push({
        code: 'author-missing',
        severity: 'warning',
        message: 'Choose who this post is by, so readers and search results can see it.',
        path: 'authorId',
        recipeId: null,
        recipeIssue: null,
      });
    }
    if (!post['metaDescription']) {
      found.push({
        code: 'meta-description-missing',
        severity: 'warning',
        message: 'Add a description for search results.',
        path: 'metaDescription',
        recipeId: null,
        recipeIssue: null,
      });
    }
    return found;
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
      return json(route, 200, { items: [site], nextCursor: null });
    }
    if (path === 'sites/apple-pie') {
      return json(route, 200, site);
    }
    if (path === 'sites/apple-pie/categories' || path === 'sites/apple-pie/tags') {
      return json(route, 200, { items: [], nextCursor: null });
    }
    if (path === 'sites/apple-pie/post-authors') {
      return json(route, 200, { items: WRITERS, nextCursor: null });
    }
    if (path === 'sites/apple-pie/posts') {
      listed.push(url.searchParams.get('review'));
      return json(route, 200, { items: [], nextCursor: null });
    }
    if (path === `sites/apple-pie/posts/${POST_ID}` && method === 'GET') {
      return json(route, 200, post);
    }
    if (path === `sites/apple-pie/posts/${POST_ID}` && method === 'PUT') {
      const { content } = request.postDataJSON() as { content: Content & Record<string, unknown> };
      order.push('save');
      return json(
        route,
        200,
        move({
          title: content.title,
          excerpt: content['excerpt'] ?? null,
          authorId: content.authorId,
          authorName: WRITERS.find((writer) => writer.id === content.authorId)?.name ?? null,
          metaDescription: content.metaDescription,
          body: content.body,
        }),
      );
    }
    if (path === `sites/apple-pie/posts/${POST_ID}/readiness`) {
      order.push('readiness');
      const found = items();
      return json(route, 200, {
        postId: POST_ID,
        version: post['version'],
        ready: !found.some((item) => item['severity'] === 'blocking'),
        items: found,
      });
    }
    if (path === `sites/apple-pie/posts/${POST_ID}/revisions`) {
      return json(route, 200, {
        items: [{ id: 'r1', number: 1, kind: 'published', at: '2026-11-01T12:00:00Z' }],
        nextCursor: null,
      });
    }
    if (path === `sites/apple-pie/posts/${POST_ID}/revisions/compare`) {
      return json(route, 200, {
        from: { revision: 'r1', number: 1, at: '2026-11-01T12:00:00Z' },
        to: { revision: null, number: null, at: '2026-11-27T10:00:00Z' },
        fields: [{ field: 'slug', from: 'apple-pie', to: 'apple-pie', changed: false }],
        blocks: [],
      });
    }
    const action = ACTION.exec(path);
    if (action && method === 'POST') {
      const body = request.postDataJSON() as Record<string, unknown>;
      const kind = action[1];
      asked.push({ action: kind, body, key: request.headers()['idempotency-key'] ?? null });
      order.push(kind);
      if (body['version'] !== post['version']) {
        return json(route, 409, { status: 409, code: 'post-changed', title: 'Changed.' });
      }
      switch (kind) {
        case 'publish':
        case 'approve': {
          const current = move({
            status: 'publishing',
            firstPublishedAt: '2026-11-30T12:00:00Z',
            review: 'none',
            reviewChangedAt: null,
          });
          return json(route, 200, {
            current,
            changed: true,
            revision: 'pub-1',
            number: 3,
            at: '2026-11-30T12:00:00Z',
          });
        }
        case 'schedule': {
          const current = move({ status: 'scheduled', scheduledAt: '2030-03-14T14:00:00Z' });
          return json(route, 200, {
            current,
            changed: true,
            scheduledAt: '2030-03-14T14:00:00Z',
            timeZone: site.timeZone,
            localDate: '2030-03-14',
            localTime: '09:00',
          });
        }
        case 'unschedule':
          return json(route, 200, {
            current: move({ status: 'draft', scheduledAt: null }),
            changed: true,
          });
        case 'unpublish':
          return json(route, 200, { current: move({ status: 'unpublished' }), changed: true });
        case 'submit':
          return json(route, 200, {
            current: move({ review: 'submitted', reviewChangedAt: '2026-11-30T12:00:00Z' }),
            changed: true,
          });
        case 'return':
          return json(route, 200, {
            current: move({
              review: 'returned',
              reviewNote: body['note'],
              reviewChangedAt: '2026-11-30T12:05:00Z',
            }),
            changed: true,
          });
      }
    }
    return json(route, 404, { status: 404, code: 'not-found', title: 'Not found.' });
  });
  return { order, asked, listed };
}

async function openPanel(page: Page, button = 'Publish', heading = 'Publish') {
  // By keyboard: WebKit, like Safari, never focuses a button a mouse presses, so focus would have nowhere to come back to.
  await page.getByRole('button', { name: button, exact: true }).focus();
  await page.keyboard.press('Enter');
  const panel = page.getByRole('dialog', { name: heading });
  await expect(panel).toBeVisible();
  return panel;
}

test('leads an Editor from "choose who this post is by" to the box, and tells an Author who can (PP5.20)', async ({
  page,
}) => {
  await standIn(page, {
    post: { authorId: null, authorName: null, metaDescription: 'A pie from home.' },
  });
  await page.goto(EDITOR);
  await expect(page.getByRole('heading', { level: 1, name: 'Apple pie' })).toBeVisible();

  const panel = await openPanel(page);
  const item = panel.locator('.item', { hasText: 'Choose who this post is by' });
  await expect(item).toContainText("Who it's by");
  // Theirs to put right, so it says nothing about anybody else.
  await expect(item).not.toContainText('An editor or');

  await item.getByRole('button', { name: /^Show me/ }).click();
  await expect(panel).toBeHidden();
  const writer = page.getByRole('combobox', { name: 'Writer' });
  await expect(writer).toBeFocused();
  await expect(writer).toHaveValue('');

  // Chosen here, the item goes: the check is of the post as it then stands.
  await writer.selectOption({ label: 'Sam Crumb' });
  await expect(page.locator('pp-save-status')).toContainText('Saved');
  const again = await openPanel(page);
  await expect(again.locator('.item', { hasText: 'Choose who this post is by' })).toHaveCount(0);
});

test('tells an Author who chooses the byline, with no way to it (PP5.20)', async ({ page }) => {
  await standIn(page, {
    post: {
      authorId: null,
      authorName: null,
      metaDescription: 'A pie from home.',
      // Nothing blocking left, so what the byline item does to the action is the only thing on trial.
      body: { version: 1, doc: { type: 'doc', content: [paragraph('Preheat the oven.')] } },
    },
    site: { role: 'author' },
  });
  await page.goto(EDITOR);
  await expect(page.getByRole('heading', { level: 1, name: 'Apple pie' })).toBeVisible();
  // No picker for them: their byline is a sentence.
  await expect(page.getByRole('combobox', { name: 'Writer' })).toBeHidden();

  const panel = await openPanel(page);
  const item = panel.locator('.item', { hasText: 'Choose who this post is by' });
  await expect(item).toContainText("An editor or this blog's owner chooses who a post is by.");
  await expect(item.getByRole('button', { name: /^Show me/ })).toHaveCount(0);
  // A warning never holds publishing back.
  await expect(panel.getByRole('button', { name: 'Publish now' })).toBeEnabled();
});

test('finds what must be fixed, goes to each place, and publishes by keyboard', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto(EDITOR);
  await expect(page.getByRole('heading', { level: 1, name: 'Apple pie' })).toBeVisible();

  let panel = await openPanel(page);
  await expect(panel.getByText('This post is a draft. Nobody sees it yet.')).toBeVisible();
  const publish = panel.getByRole('button', { name: 'Publish now' });
  await expect(panel.locator('.item')).toHaveCount(2);
  await expect(publish).toBeDisabled();

  // The field: the panel closes and the box is ready to type in.
  await panel
    .locator('.item')
    .first()
    .getByRole('button', { name: /^Show me/ })
    .click();
  await expect(panel).toBeHidden();
  const description = page.getByRole('textbox', { name: /^Search description/ });
  await expect(description).toBeFocused();
  await description.fill('A pie from home.');

  // The block: its own place in the post.
  panel = await openPanel(page);
  await expect(panel.locator('.item')).toHaveCount(1);
  await panel
    .locator('.item')
    .getByRole('button', { name: /^Show me/ })
    .click();
  await expect(panel).toBeHidden();
  const words = page.getByRole('textbox', { name: 'Post', exact: true });
  await expect(words).toBeFocused();
  await expect
    .poll(() =>
      page.evaluate(() => window.getSelection()?.anchorNode?.parentElement?.textContent ?? ''),
    )
    .toBe('Add [[fruit]].');
  await page.keyboard.press('End');
  for (let i = 0; i < '[[fruit]].'.length; i++) {
    await page.keyboard.press('Backspace');
  }
  await page.keyboard.type('apples.');

  // Saving goes first, then the check: what's published is what is on the screen.
  panel = await openPanel(page);
  await expect(panel.getByText('Nothing to fix. Your post is ready.')).toBeVisible();
  expect(api.order.filter((step) => step !== 'readiness').length).toBeGreaterThan(0);
  expect(api.order.at(-2)).toBe('save');
  const now = panel.getByRole('button', { name: 'Publish now' });
  await now.focus();
  await page.keyboard.press('Enter');

  await expect(panel).toBeHidden();
  // Focus comes home to Publish, where the person started.
  await expect(page.getByRole('button', { name: 'Publish', exact: true })).toBeFocused();
  await expect(page.locator('pp-toast-region')).toContainText(
    'Your post is on its way to your blog.',
  );
  await expect(page.locator('pp-page-header')).toContainText('Publishing…');
  expect(api.asked).toEqual([
    {
      action: 'publish',
      body: { version: expect.stringMatching(/^v\d+$/) },
      key: expect.stringMatching(/^post-publish-/),
    },
  ]);
});

test('sets a time in the site zone and cancels it', async ({ page }) => {
  const api = await standIn(page, {
    post: {
      metaDescription: 'A pie.',
      body: { version: 1, doc: { type: 'doc', content: [paragraph('Bake.')] } },
    },
  });
  await page.goto(EDITOR);
  let panel = await openPanel(page);
  await panel.getByRole('radio', { name: 'Later' }).check();
  await panel.getByLabel('Day').fill('2030-03-14');
  await panel.getByLabel('Time (Chicago time)').fill('09:00');
  await panel.getByRole('button', { name: 'Schedule', exact: true }).click();

  await expect(page.locator('pp-toast-region')).toContainText(
    'Set to publish Thursday, March 14, 2030',
  );
  await expect(page.locator('pp-page-header')).toContainText('Scheduled');
  expect(api.asked.at(-1)).toEqual(
    expect.objectContaining({
      action: 'schedule',
      body: expect.objectContaining({ date: '2030-03-14', time: '09:00' }),
    }),
  );

  panel = await openPanel(page);
  await expect(panel.getByRole('radio', { name: 'Later' })).toBeChecked();
  await panel.getByRole('button', { name: 'Cancel the time' }).click();
  await expect(page.locator('pp-page-header')).toContainText('Draft');
  expect(api.asked.at(-1)).toEqual(expect.objectContaining({ action: 'unschedule' }));
});

test("an Author reads a reviewer's note as written, and submits again", async ({ page }) => {
  const api = await standIn(page, {
    post: {
      metaDescription: 'A pie.',
      body: { version: 1, doc: { type: 'doc', content: [paragraph('Bake.')] } },
      review: 'returned',
      reviewNote: 'Add a photo.\nThanks!',
    },
    site: { role: 'author', reviewRequired: true },
  });
  await page.goto(EDITOR);
  await expect(page.locator('ppa-post-editor .note-text').first()).toHaveText(
    'Add a photo.\nThanks!',
    {
      useInnerText: true,
    },
  );
  const panel = await openPanel(page, 'Submit', 'Submit for review');
  await expect(panel.getByRole('button', { name: 'Publish now' })).toHaveCount(0);
  await panel.getByRole('button', { name: 'Submit again' }).click();
  await expect(page.locator('pp-page-header')).toContainText('Waiting for review');
  expect(api.asked.at(-1)).toEqual(expect.objectContaining({ action: 'submit' }));
});

const LIVE = {
  status: 'published',
  firstPublishedAt: '2026-11-01T12:00:00Z',
  metaDescription: 'A pie.',
};

test('takes a live post down after asking, and focus comes home', async ({ page }) => {
  const api = await standIn(page, { post: LIVE });
  await page.goto(EDITOR);
  const panel = await openPanel(page);
  const link = panel.getByRole('link', { name: /^apple-pie\.pantrypress\.app/ });
  await expect(link).toHaveAttribute('href', 'https://apple-pie.pantrypress.app/apple-pie/');
  await panel.getByRole('button', { name: 'Take it down…' }).focus();
  await page.keyboard.press('Enter');
  const question = page.getByRole('alertdialog', { name: 'Take this post down?' });
  await expect(question.getByRole('button', { name: 'Keep it up' })).toBeFocused();
  expect(api.asked).toEqual([]);

  await question.getByRole('button', { name: 'Take it down' }).focus();
  await page.keyboard.press('Enter');

  await expect(question).toBeHidden();
  await expect(panel).toBeHidden();
  await expect(page.getByRole('button', { name: 'Publish', exact: true })).toBeFocused();
  await expect(page.locator('pp-page-header')).toContainText('Taken down');
});

test('a reviewer finds the queue, sends a post back with a note, and Cancel sends nothing', async ({
  page,
}) => {
  const api = await standIn(page, {
    post: {
      review: 'submitted',
      reviewChangedAt: '2026-11-30T12:00:00Z',
      metaDescription: 'A pie.',
      body: { version: 1, doc: { type: 'doc', content: [paragraph('Bake.')] } },
    },
  });
  await page.goto('/dashboard/sites/apple-pie/posts');
  await page.getByRole('tab', { name: 'Waiting for review' }).click();
  await expect(page).toHaveURL(/\?review=submitted$/);
  await expect(page.getByText('Nothing waiting for review')).toBeVisible();
  expect(api.listed.at(-1)).toBe('submitted');

  await page.goto(EDITOR);
  const panel = await openPanel(page);
  await panel.getByRole('button', { name: 'Send back' }).click();
  const question = page.getByRole('dialog', { name: 'Send this post back?' });
  await question.getByRole('button', { name: 'Cancel' }).click();
  await expect(question).toBeHidden();
  expect(api.asked).toEqual([]);

  await panel.getByRole('button', { name: 'Send back' }).click();
  await question
    .getByRole('textbox', { name: /^Note to the writer/ })
    .fill('Add a photo.\nThanks!');
  await question.getByRole('button', { name: 'Send back' }).click();
  await expect(page.locator('pp-page-header')).toContainText('Sent back');
  expect(api.asked).toEqual([
    expect.objectContaining({
      action: 'return',
      body: expect.objectContaining({ note: 'Add a photo.\nThanks!' }),
    }),
  ]);
});

test.describe('axe, contrast included', () => {
  for (const mode of ['light', 'dark'] as const) {
    test(`passes on the panel and its questions in ${mode} mode`, async ({ page }) => {
      await standIn(page, { post: { review: 'returned', reviewNote: 'Add a photo.' } });
      await page.emulateMedia({ colorScheme: mode });
      await page.goto(EDITOR);
      await expect(page.getByRole('heading', { level: 1, name: 'Apple pie' })).toBeVisible();
      const check = async () =>
        (await new AxeBuilder({ page }).withTags(WCAG).analyze()).violations.map(
          (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
        );
      expect(await check()).toEqual([]);

      const panel = await openPanel(page);
      await expect(panel.locator('.item').first()).toBeVisible();
      await panel.getByRole('radio', { name: 'Later' }).check();
      expect(await check()).toEqual([]);
    });
  }

  const states = {
    'sending back': { review: 'submitted', reviewChangedAt: '2026-11-30T12:00:00Z' },
    'a live post and taking it down': LIVE,
    'a missed time': { status: 'scheduled', scheduledAt: '2026-01-01T12:00:00Z' },
  };
  for (const mode of ['light', 'dark'] as const) {
    for (const [name, post] of Object.entries(states)) {
      test(`passes on ${name} in ${mode} mode`, async ({ page }) => {
        await standIn(page, { post });
        await page.emulateMedia({ colorScheme: mode });
        await page.goto(EDITOR);
        const panel = await openPanel(page);
        await expect(panel.locator('.item').first()).toBeVisible();
        const check = async () =>
          (await new AxeBuilder({ page }).withTags(WCAG).analyze()).violations.map(
            (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
          );
        expect(await check()).toEqual([]);
        if (name === 'sending back') {
          await panel.getByRole('button', { name: 'Send back' }).click();
          await expect(page.getByRole('dialog', { name: 'Send this post back?' })).toBeVisible();
          expect(await check()).toEqual([]);
        } else if (name !== 'a missed time') {
          await panel.getByRole('button', { name: 'Take it down…' }).click();
          await expect(
            page.getByRole('alertdialog', { name: 'Take this post down?' }),
          ).toBeVisible();
          expect(await check()).toEqual([]);
        } else {
          await expect(panel.getByText("This post didn't publish at its time")).toBeVisible();
        }
      });
    }
  }
});

test.describe('on a phone', () => {
  test.skip(({ browserName }) => browserName !== 'chromium', 'Device emulation is Chromium-only.');
  test.use(PHONE);

  test('the panel fits the screen, and every control fits a finger', async ({ page }) => {
    await standIn(page);
    await page.goto(EDITOR);
    await page.getByRole('button', { name: 'Publish', exact: true }).tap();
    const panel = page.getByRole('dialog', { name: 'Publish' });
    await expect(panel.locator('.item').first()).toBeVisible();
    await panel.getByRole('radio', { name: 'Later' }).tap();
    await expect(panel.getByLabel('Day')).toBeVisible();
    expect(await phoneProblems(page)).toEqual([]);
  });

  test('a live post fits too, its address included', async ({ page }) => {
    await standIn(page, { post: LIVE });
    await page.goto(EDITOR);
    await page.getByRole('button', { name: 'Publish', exact: true }).tap();
    const panel = page.getByRole('dialog', { name: 'Publish' });
    await expect(panel.getByRole('link', { name: /^apple-pie/ })).toBeVisible();
    expect(await phoneProblems(page)).toEqual([]);
  });
});
