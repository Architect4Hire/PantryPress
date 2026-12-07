import AxeBuilder from '@axe-core/playwright';
import { expect, Page, Route, test } from '@playwright/test';

/*
 * Deleting posts and the trash in a browser (PP5.22, POST-004, SITE-010), with the gateway and the API stood in for at
 * the network: deleting from the list after being asked, with Undo; searching by title; putting a post back from the
 * Trash tab, and - when another post took its address while it was in there - putting it back at a nearby one
 * (PP5.21); a post readers see told to be taken down first; deleting from the editor; and axe with contrast on in both
 * modes. What the server keeps, frees, and refuses is proven in its own tests; here only what the screen asks for and
 * does with each answer is.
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

interface Post {
  id: string;
  title: string;
  slug: string;
  status: 'draft' | 'published';
  deleted: boolean;
}

/** Answers the admin surface for one browser, with a post list and a trash it keeps as the API would. */
async function standIn(page: Page, options: { takenOnPutBack?: boolean } = {}) {
  const posts: Post[] = [
    { id: 'p1', title: 'Lemon tart', slug: 'lemon-tart', status: 'draft', deleted: false },
    { id: 'p2', title: 'Plum galette', slug: 'plum-galette', status: 'draft', deleted: false },
    { id: 'p3', title: 'Rye bread', slug: 'rye-bread', status: 'published', deleted: false },
  ];
  const requests: string[] = [];
  const keys: string[] = [];
  const json = (route: Route, status: number, body?: unknown) =>
    route.fulfill({
      status,
      contentType: status >= 400 ? 'application/problem+json' : 'application/json',
      body: body === undefined ? '' : JSON.stringify(body),
    });
  const summary = (post: Post) => ({
    id: post.id,
    version: 'v1',
    title: post.title,
    slug: post.slug,
    excerpt: null,
    authorId: VIEW.accountId,
    authorName: 'Robin Baker',
    status: post.status,
    scheduledAt: null,
    firstPublishedAt: post.status === 'published' ? '2026-11-01T12:00:00Z' : null,
    updatedOn: null,
    deletedAt: post.deleted ? '2026-11-15T09:00:00Z' : null,
    review: 'none',
    reviewChangedAt: null,
    createdAt: '2026-11-14T18:00:00Z',
    updatedAt: '2026-11-14T18:30:00Z',
  });
  const detail = (post: Post) => ({
    ...summary(post),
    body: { version: 1, doc: { type: 'doc', content: [{ type: 'paragraph' }] } },
    seoTitle: null,
    metaDescription: null,
    canonicalUrl: null,
    featuredImage: null,
    pinnableImage: null,
    reviewNote: null,
    categories: [],
    tags: [],
    revision: null,
  });

  await page.route('**/api/v1/**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname.replace('/api/v1/', '');
    const method = request.method();
    requests.push(`${method} ${path}${url.search}`);
    const key = request.headers()['idempotency-key'];
    if (key !== undefined) {
      keys.push(key);
    }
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
    if (path === 'sites/apple-pie/post-authors') {
      return json(route, 200, {
        items: [{ id: VIEW.accountId, name: 'Robin Baker' }],
        nextCursor: null,
      });
    }
    if (path === 'sites/apple-pie/posts' && method === 'GET') {
      const deleted = url.searchParams.get('deleted') === 'true';
      const search = (url.searchParams.get('search') ?? '').toLowerCase();
      const items = posts
        .filter((post) => post.deleted === deleted)
        .filter((post) => post.title.toLowerCase().includes(search))
        .map(summary);
      return json(route, 200, { items, nextCursor: null });
    }
    const one = /^sites\/apple-pie\/posts\/(\w+)$/.exec(path);
    if (one && method === 'GET') {
      const found = posts.find((post) => post.id === one[1]);
      return found
        ? json(route, 200, detail(found))
        : json(route, 404, { status: 404, code: 'post-not-found', title: 'No post.' });
    }
    if (one && method === 'DELETE') {
      const found = posts.find((post) => post.id === one[1]);
      if (found && found.status === 'published') {
        return json(route, 409, {
          status: 409,
          code: 'post-not-draft',
          title:
            'Readers see this post, or soon will. Unpublish it, or cancel its scheduled time, then delete it.',
        });
      }
      if (found) {
        found.deleted = true;
      }
      return route.fulfill({ status: 204 });
    }
    const back = /^sites\/apple-pie\/posts\/(\w+)\/restore$/.exec(path);
    if (back && method === 'POST') {
      const found = posts.find((post) => post.id === back[1]);
      const asked = request.postDataJSON() as { slug?: string; deriveSlug?: boolean } | null;
      if (found === undefined) {
        return json(route, 404, { status: 404, code: 'post-not-found', title: 'No post.' });
      }
      // Its own address is taken, and only a put-back that asks for a new one gets past it (PP5.21).
      if (options.takenOnPutBack && asked?.deriveSlug !== true) {
        return json(route, 409, {
          status: 409,
          code: 'post-slug-taken',
          title: 'Another post already uses that web address. Pick a different one.',
        });
      }
      if (asked?.deriveSlug === true && options.takenOnPutBack) {
        found.slug = `${found.slug}-2`;
      }
      found.deleted = false;
      return json(route, 200, detail(found));
    }
    return json(route, 404, { status: 404, code: 'not-found', title: "We couldn't find that." });
  });
  return { requests, keys, posts };
}

const POSTS = '/dashboard/sites/apple-pie/posts';
const rows = (page: Page) => page.locator('.post .title');
const toasts = (page: Page) => page.getByRole('region', { name: 'Notifications' });

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  return results.violations.map(
    (v) => `${v.id}: ${v.nodes.map((node) => node.target.join(' ')).join(', ')}`,
  );
}

test('deletes a post after asking, offers Undo, and puts it back from the trash', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto(POSTS);
  await expect(page.getByRole('heading', { level: 1, name: 'Posts' })).toBeVisible();
  await expect(rows(page)).toHaveText(['Lemon tart', 'Plum galette', 'Rye bread']);

  // Asking first, and Cancel leaves the post where it is.
  await page.getByRole('button', { name: 'Delete Lemon tart' }).click();
  const question = page.getByRole('alertdialog');
  await expect(question).toContainText('Move this post to the trash?');
  await question.getByRole('button', { name: 'Cancel' }).click();
  await expect(rows(page)).toHaveText(['Lemon tart', 'Plum galette', 'Rye bread']);

  await page.getByRole('button', { name: 'Delete Lemon tart' }).click();
  await question.getByRole('button', { name: 'Move to trash' }).click();
  await expect(toasts(page).getByText('“Lemon tart” is in the trash.')).toBeVisible();
  await expect(rows(page)).toHaveText(['Plum galette', 'Rye bread']);
  // The row that was pressed has gone, so focus is on the list: a real browser's inertness and focus return are the
  // only place this can be proven (jsdom has neither).
  await expect(page.locator('pp-list')).toBeFocused();

  // Undo on the toast puts it straight back.
  await page.getByRole('button', { name: 'Undo' }).click();
  await expect(rows(page)).toHaveText(['Lemon tart', 'Plum galette', 'Rye bread']);

  // Deleted again, it waits in the Trash tab, reachable by keyboard from the tabs.
  await page.getByRole('button', { name: 'Delete Lemon tart' }).click();
  await question.getByRole('button', { name: 'Move to trash' }).click();
  await expect(rows(page)).toHaveText(['Plum galette', 'Rye bread']);
  await page.getByRole('tab', { name: 'All posts' }).focus();
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowRight');
  await expect(page.getByRole('tab', { name: 'Trash' })).toHaveAttribute('aria-selected', 'true');
  await expect(page).toHaveURL(/\?deleted=true$/);
  await expect(rows(page)).toHaveText(['Lemon tart']);

  await page.getByRole('button', { name: 'Put back Lemon tart' }).click();
  await expect(toasts(page).getByText('“Lemon tart” is back in your posts.')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Nothing in the trash' })).toBeVisible();
  // Each press carried a key of its own, so a retried press is never a second delete (PP1.9).
  expect(new Set(api.keys).size).toBe(api.keys.length);
});

test('puts a post back at a new address when another post took its own (PP5.21)', async ({
  page,
}) => {
  const api = await standIn(page, { takenOnPutBack: true });
  await page.goto(`${POSTS}?deleted=true`);
  api.posts[0].deleted = true;
  await page.reload();
  await expect(rows(page)).toHaveText(['Lemon tart']);

  await page.getByRole('button', { name: 'Put back Lemon tart' }).click();
  const question = page.getByRole('alertdialog');
  await expect(question).toContainText('Put it back at another address?');
  await expect(question).toContainText("This post's web address isn't free any more.");

  await question.getByRole('button', { name: 'Put it back' }).click();
  await expect(toasts(page).getByText('“Lemon tart” is back, at /lemon-tart-2/.')).toBeVisible();
  await expect(page.locator('pp-list')).toBeFocused();
  await expect(page.getByRole('heading', { name: 'Nothing in the trash' })).toBeVisible();
  expect(api.requests).toContain('POST sites/apple-pie/posts/p1/restore');
});

test('searches the list by title, and says when nothing matches', async ({ page }) => {
  const api = await standIn(page);
  await page.goto(POSTS);
  const search = page.getByRole('searchbox', { name: 'Search posts' });
  await search.fill('galette');
  await search.press('Enter');

  await expect(page).toHaveURL(/\?q=galette$/);
  await expect(rows(page)).toHaveText(['Plum galette']);
  expect(api.requests).toContain('GET sites/apple-pie/posts?search=galette');
  // A search is a move within the screen: focus stays in the box the reader typed in.
  await expect(search).toBeFocused();

  await page.reload();
  await expect(rows(page)).toHaveText(['Plum galette']);

  await search.fill('nothing like it');
  await search.press('Enter');
  await expect(page.getByRole('heading', { name: 'No posts match' })).toBeVisible();
  await page.getByRole('button', { name: 'Show all posts' }).click();
  await expect(page).toHaveURL(new RegExp(`${POSTS}$`));
  await expect(rows(page)).toHaveText(['Lemon tart', 'Plum galette', 'Rye bread']);
});

test('tells a post readers can see to be taken down first', async ({ page }) => {
  const api = await standIn(page);
  await page.goto(POSTS);
  await page.getByRole('button', { name: 'Delete Rye bread' }).click();

  const question = page.getByRole('alertdialog');
  await expect(question).toContainText('Take this post down first');
  await expect(question).toContainText('Readers can see this post.');
  await expect(question.getByRole('button', { name: 'Move to trash' })).toHaveCount(0);
  await question.getByRole('link', { name: 'Open the post' }).click();

  await expect(page).toHaveURL(`${POSTS}/p3`);
  expect(api.requests.filter((made) => made.startsWith('DELETE'))).toEqual([]);
});

test('deletes a post from its editor, which then says it is in the trash', async ({ page }) => {
  await standIn(page);
  await page.goto(`${POSTS}/p1`);
  await expect(page.getByRole('heading', { level: 1, name: 'Lemon tart' })).toBeVisible();

  await page.getByRole('button', { name: 'Delete', exact: true }).click();
  const question = page.getByRole('alertdialog');
  await expect(question).toContainText('Move this post to the trash?');
  await question.getByRole('button', { name: 'Move to trash' }).click();

  // The notice says so in the editor, and the one polite announcer says it too: the notice itself is what is asserted.
  const inTheTrash = page.locator('pp-notice').filter({ hasText: 'This post is in the trash' });
  await expect(toasts(page).getByText('“Lemon tart” is in the trash.')).toBeVisible();
  await expect(inTheTrash).toBeVisible();
  // The header's Delete has gone with the post, so focus is on the one way back rather than on nothing.
  await expect(inTheTrash.getByRole('button', { name: 'Put it back', exact: true })).toBeFocused();
  // Nothing in the trash is edited, so the title is read-only until it is put back.
  await expect(page.locator('[data-field="title"]')).toHaveAttribute('readonly', '');

  await inTheTrash.getByRole('button', { name: 'Put it back', exact: true }).click();
  await expect(inTheTrash).toHaveCount(0);
});

for (const mode of ['light', 'dark'] as const) {
  test(`the list and its questions have no accessibility violations in ${mode} mode`, async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme: mode });
    await standIn(page);
    await page.goto(POSTS);
    await expect(rows(page)).toHaveCount(3);
    expect(await violations(page)).toEqual([]);

    await page.getByRole('button', { name: 'Delete Lemon tart' }).click();
    await expect(page.getByRole('alertdialog')).toBeVisible();
    expect(await violations(page)).toEqual([]);
    await page.getByRole('button', { name: 'Cancel' }).click();

    await page.getByRole('tab', { name: 'Trash' }).click();
    await expect(page.getByRole('heading', { name: 'Nothing in the trash' })).toBeVisible();
    expect(await violations(page)).toEqual([]);
  });
}
