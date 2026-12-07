import AxeBuilder from '@axe-core/playwright';
import { expect, Page, Route, test } from '@playwright/test';
import { PHONE, phoneProblems } from './phone';

/*
 * The photo library in a browser (PP6.9, MED-001 to MED-005), with the gateway and the API stood in for at the network:
 * reaching Photos from the site's navigation, its photos with their pictures and where each stands, the storage they use,
 * uploading by the file picker with the bytes sent as they are, a photo's words saved as they are typed and its subject
 * moved by keyboard, choosing a photo for a post's featured image, and axe with contrast on in both modes and on a phone.
 * What the server keeps and refuses is proven in its own tests; here only what the screen sends and shows.
 */

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const ME = '7f1f5c9a-1d2b-4c3d-9e4f-5a6b7c8d9e0f';
const VIEW = {
  stage: 'complete',
  accountId: ME,
  email: 'cook@example.test',
  emailVerified: true,
  secondFactorVerified: false,
};
const APPLE = {
  slug: 'apple-pie',
  name: 'Apple Pie Club',
  status: 'live',
  role: 'owner',
  host: 'apple-pie.pantrypress.app',
  tagline: '',
  timeZone: 'America/Chicago',
  reviewRequired: false,
  locale: 'en-US',
  createdAt: '2026-10-01T12:00:00Z',
};
const PIE_ID = '11111111-1111-4111-8111-111111111111';
const NEW_ID = '66666666-6666-4666-8666-666666666666';

/** The smallest photo a browser draws: one pixel, as a PNG. */
const PIXEL = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==',
  'base64',
);

const photo = (id: string, fileName: string, extra: Record<string, unknown> = {}) => ({
  id,
  fileName,
  type: 'jpeg',
  sizeBytes: 3_145_728,
  status: 'ready',
  createdAt: new Date(Date.now() - 60_000).toISOString(),
  problem: null,
  width: 4032,
  height: 3024,
  altText: 'A pie cooling on a rack',
  caption: null,
  credit: null,
  focalX: 500,
  focalY: 500,
  uploaderId: ME,
  updatedAt: new Date(Date.now() - 60_000).toISOString(),
  version: '1',
  ...extra,
});

async function standIn(page: Page) {
  const photos = new Map<string, ReturnType<typeof photo>>([[PIE_ID, photo(PIE_ID, 'pie.jpg')]]);
  const uploads: { name: string | null; type: string | undefined; bytes: number }[] = [];
  const changes: Record<string, unknown>[] = [];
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
    if (path === 'sites/apple-pie/media/storage') {
      return json(route, 200, { usedBytes: 1_288_490_189, limitBytes: 2_147_483_648 });
    }
    if (path === 'sites/apple-pie/media' && method === 'GET') {
      const status = url.searchParams.get('status');
      const items = [...photos.values()]
        .reverse()
        .filter((p) => status === null || p.status === status);
      return json(route, 200, { items, nextCursor: null });
    }
    if (path === 'sites/apple-pie/media' && method === 'POST') {
      const body = request.postDataBuffer();
      uploads.push({
        name: url.searchParams.get('fileName'),
        type: request.headers()['content-type'],
        bytes: body?.length ?? 0,
      });
      const made = photo(NEW_ID, url.searchParams.get('fileName') ?? '', {
        status: 'staged',
        width: null,
        height: null,
        altText: null,
        sizeBytes: body?.length ?? 0,
      });
      photos.set(NEW_ID, made);
      return json(route, 201, {
        id: made.id,
        fileName: made.fileName,
        type: 'jpeg',
        sizeBytes: made.sizeBytes,
        status: 'staged',
        createdAt: made.createdAt,
      });
    }
    const preview = /^sites\/apple-pie\/media\/([0-9a-f-]+)\/preview$/.exec(path);
    if (preview) {
      return photos.get(preview[1])?.status === 'ready'
        ? route.fulfill({ status: 200, contentType: 'image/png', body: PIXEL })
        : json(route, 404, {
            status: 404,
            code: 'photo-preview-not-ready',
            title: "This photo can't be shown.",
          });
    }
    const one = /^sites\/apple-pie\/media\/([0-9a-f-]+)$/.exec(path);
    if (one && method === 'GET') {
      const found = photos.get(one[1]);
      return found
        ? json(route, 200, found)
        : json(route, 404, { status: 404, code: 'photo-not-found', title: 'No.' });
    }
    if (one && method === 'PUT') {
      const change = request.postDataJSON() as Record<string, unknown>;
      changes.push(change);
      const found = photos.get(one[1])!;
      const saved = { ...found, ...change, version: String(Number(found.version) + 1) };
      photos.set(one[1], saved);
      return json(route, 200, saved);
    }
    if (path.startsWith('sites/apple-pie/') && method === 'GET') {
      return json(route, 200, { items: [], nextCursor: null });
    }
    return json(route, 404, { status: 404, code: 'not-found', title: 'Not found.' });
  });
  return { photos, uploads, changes };
}

test('reaches Photos, uploads a photo as its own bytes, and saves its words and subject', async ({
  page,
  browserName,
}) => {
  const api = await standIn(page);
  await page.goto('/dashboard/sites/apple-pie');
  await page.getByRole('navigation').getByRole('link', { name: 'Photos' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Photos' })).toBeVisible();
  await expect(page).toHaveTitle('Photos - Apple Pie Club - PantryPress');
  await expect(page.getByText('1.2 GB of 2 GB used')).toBeVisible();

  const pie = page.getByRole('button', { name: /^pie\.jpg/ });
  await expect(pie).toContainText('Ready');
  await expect
    .poll(() =>
      pie.locator('img').evaluate((img: HTMLImageElement) => img.complete && img.naturalWidth),
    )
    .toBe(1);

  const chooser = page.waitForEvent('filechooser');
  await page.getByRole('button', { name: 'Upload photos' }).click();
  await (
    await chooser
  ).setFiles({ name: 'tart and plum+.png', mimeType: 'image/png', buffer: PIXEL });
  await expect(page.getByRole('button', { name: /^tart and plum\+\.png/ })).toContainText(
    'Checking',
  );
  // Playwright's WebKit records no body for a file sent as a request's body, so its bytes are counted in the other two.
  expect(api.uploads).toEqual([
    {
      name: 'tart and plum+.png',
      type: 'application/octet-stream',
      bytes: browserName === 'webkit' ? api.uploads[0]?.bytes : PIXEL.length,
    },
  ]);

  // By keyboard, so focus has a button to go back to: WebKit, like Safari, focuses nothing on a click.
  await pie.focus();
  await page.keyboard.press('Enter');
  const details = page.getByRole('dialog', { name: 'pie.jpg' });
  await details.getByRole('textbox', { name: 'Caption' }).fill('Best the day it is made.');
  await expect(details.locator('pp-save-status')).toContainText('Saved');
  const across = details.getByRole('slider', { name: 'Across' });
  await across.focus();
  await page.keyboard.press('ArrowLeft');
  await expect.poll(() => api.changes.at(-1)?.['focalX']).toBe(490);
  expect(api.changes.at(-1)).toMatchObject({
    caption: 'Best the day it is made.',
    altText: 'A pie cooling on a rack',
  });
  await page.keyboard.press('Escape');
  await expect(details).toBeHidden();
  await expect(pie).toBeFocused();
});

test.describe('axe, contrast included', () => {
  for (const mode of ['light', 'dark'] as const) {
    test(`passes on the photo library and a photo's details in ${mode} mode`, async ({ page }) => {
      await standIn(page);
      await page.emulateMedia({ colorScheme: mode });
      await page.goto('/dashboard/sites/apple-pie/media');
      await expect(page.getByText('1.2 GB of 2 GB used')).toBeVisible();
      const check = async () =>
        (await new AxeBuilder({ page }).withTags(WCAG).analyze()).violations.map(
          (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
        );
      expect(await check()).toEqual([]);
      await page.getByRole('button', { name: /^pie\.jpg/ }).click();
      await expect(page.getByRole('dialog', { name: 'pie.jpg' })).toBeVisible();
      expect(await check()).toEqual([]);
    });
  }
});

test.describe('on a phone', () => {
  test.skip(({ browserName }) => browserName !== 'chromium', 'Device emulation is Chromium-only.');
  test.use(PHONE);

  test('fits the screen, and every control fits a finger', async ({ page }) => {
    await standIn(page);
    await page.goto('/dashboard/sites/apple-pie/media');
    await expect(page.getByText('1.2 GB of 2 GB used')).toBeVisible();
    expect(await phoneProblems(page)).toEqual([]);
    await page.getByRole('button', { name: /^pie\.jpg/ }).click();
    await expect(page.getByRole('dialog', { name: 'pie.jpg' })).toBeVisible();
    expect(await phoneProblems(page)).toEqual([]);
  });
});
