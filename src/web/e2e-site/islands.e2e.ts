import AxeBuilder from '@axe-core/playwright';
import { expect, Page, test } from '@playwright/test';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

// The page's photos have no files behind them in this run (the post page's featured image, PP7.6): each is answered with
// one transparent pixel, so a failed request still fails the run.
const PIXEL = Buffer.from('R0lGODlhAQABAAAAACH5BAEKAAEALAAAAAABAAEAAAICTAEAOw==', 'base64');

test.beforeEach(async ({ page }) => {
  await page.route('**/media/**', (route) =>
    route.fulfill({ status: 200, contentType: 'image/gif', body: PIXEL }),
  );
});

/*
 * The spike's page in a browser (PP7.2, PP-D08, ARCH-008): complete without JavaScript; with it, the words never
 * hydrate and their code is never sent, and the servings island loads and hydrates only when the reader uses it, the
 * click that woke it replayed. A hydration mismatch is logged as an error, so any error fails the run.
 */

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const browserDir = join(__dirname, '..', 'dist', 'pantrypress-site', 'browser');

/** The built chunk that exports a component, found by its export, since chunk names are hashes. */
function chunkExporting(name: string): string {
  const exported = new RegExp(`export\\s*\\{[^}]*\\bas ${name}\\s*\\}`);
  const files = readdirSync(browserDir).filter(
    (file) => file.endsWith('.js') && exported.test(readFileSync(join(browserDir, file), 'utf8')),
  );
  expect(files, `one chunk exports ${name}`).toHaveLength(1);
  return files[0];
}

function scriptsRequested(page: Page): string[] {
  const files: string[] = [];
  page.on('request', (request) => {
    const path = new URL(request.url()).pathname;
    if (path.endsWith('.js')) {
      files.push(path.slice(1));
    }
  });
  return files;
}

function errorsLogged(page: Page): string[] {
  const errors: string[] = [];
  page.on('console', (message) => {
    if (message.type() === 'error') {
      errors.push(message.text());
    }
  });
  page.on('pageerror', (error) => errors.push(error.message));
  return errors;
}

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  return results.violations.map(
    (violation) =>
      `${violation.id}: ${violation.nodes.map((node) => node.target.join(' ')).join(', ')}`,
  );
}

// The page is the contract's post example (PP7.2b): its recipe card's sizes as written, 1× - its no-JS default - first.
const ONE = [
  '8 servings',
  '1 ¼ cups all-purpose flour',
  '½ cup cold butter, cubed',
  '1 cup lemon juice',
  'zest of 2 lemons',
];
const TWO = [
  '16 servings',
  '2 ½ cups all-purpose flour',
  '1 cup cold butter, cubed',
  '2 cups lemon juice',
  'zest of 2 lemons',
];

test.describe('without JavaScript', () => {
  test.use({ javaScriptEnabled: false });

  test('the page is complete and shows the default size of its card', async ({ page }) => {
    await page.goto('/');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lemon tart');
    await expect(page.locator('main .pps-post__dek')).toHaveText(
      'A sharp, silky tart with a crisp shell.',
    );
    // The body's sanitized HTML is in the page the server sent (PP7.3).
    await expect(page.getByRole('heading', { level: 2, name: 'The shell' })).toHaveAttribute(
      'id',
      'the-shell',
    );
    await expect(page.getByRole('button', { name: '1×' })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.locator('pps-serving-switch').getByRole('listitem')).toHaveText(ONE);
  });
});

// RND-002, PP7.3: the server's response holds the page data's HTML segment exactly as the sanitizer wrote it.
test('the server sends the body HTML as page data holds it, and never again for hydration', async ({
  request,
}) => {
  const html = await (await request.get('/')).text();
  // PP7.6: the body renders in hydrate never, so the page data handed to the browser leaves its HTML out.
  const state = /<script id="ng-state" type="application\/json">([\s\S]*?)<\/script>/.exec(
    html,
  )![1];
  expect(state).toContain('pp-page-data');
  expect(state).not.toContain('crisp, buttery shell');
  expect(html).toContain(
    '<p>This tart is all about <strong>contrast</strong>: a crisp, buttery shell and a filling sharp enough to make you blink.</p><h2 id="the-shell">The shell</h2><p>Keep everything cold.</p>',
  );
});

// axe runs in the page, so it cannot run with JavaScript off: the server's HTML is checked with every script file
// refused instead, which leaves the page exactly as it was rendered.
test('the server-rendered page alone is accessible', async ({ page }) => {
  await page.route('**/*.js', (route) => route.abort());
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lemon tart');
  expect(await violations(page)).toEqual([]);
});

test.describe('with JavaScript', () => {
  test('only the island hydrates, and only when the reader uses it', async ({ page }) => {
    const island = chunkExporting('ServingSwitch');
    const words = chunkExporting('PostHead');
    const requested = scriptsRequested(page);
    const errors = errorsLogged(page);

    await page.goto('/');
    await page.waitForLoadState('networkidle');
    expect(requested.some((file) => file.startsWith('main-'))).toBe(true);
    expect(requested).not.toContain(island);

    await page.getByRole('button', { name: '2×' }).click();
    await expect(page.getByRole('button', { name: '2×' })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByRole('button', { name: '1×' })).toHaveAttribute('aria-pressed', 'false');
    await expect(page.locator('pps-serving-switch').getByRole('listitem')).toHaveText(TWO);
    expect(requested).toContain(island);

    await page.getByRole('button', { name: '1×' }).click();
    await expect(page.locator('pps-serving-switch').getByRole('listitem')).toHaveText(ONE);

    await page.waitForLoadState('networkidle');
    expect(requested).not.toContain(words);
    expect(errors).toEqual([]);
    expect(await violations(page)).toEqual([]);
  });
});

// The browser never fetches page data (PP7.2): when a page arrives without its page data - Angular's own hydration
// data still there - the reader must still have everything the server rendered, never less with JavaScript than
// without it.
test('a page that arrives without its page data keeps what the server rendered', async ({
  page,
}) => {
  const errors = errorsLogged(page);
  await page.route('/', async (route) => {
    const response = await route.fetch();
    const html = (await response.text()).replace(
      /(<script id="ng-state" type="application\/json">)(?<json>[\s\S]*?)(<\/script>)/,
      (_whole, open: string, json: string, close: string) => {
        const state = JSON.parse(json) as Record<string, unknown>;
        expect(state['pp-page-data']).toBeDefined();
        delete state['pp-page-data'];
        return `${open}${JSON.stringify(state)}${close}`;
      },
    );
    await route.fulfill({ response, body: html });
  });
  await page.goto('/');
  await page.waitForLoadState('networkidle');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lemon tart');
  await expect(page.locator('main .pps-post__dek')).toHaveText(
    'A sharp, silky tart with a crisp shell.',
  );
  await expect(page.getByRole('heading', { level: 2, name: 'The shell' })).toBeVisible();
  await expect(page.locator('pps-serving-switch').getByRole('listitem')).toHaveText(ONE);
  expect(errors).toEqual(['Page data missing.']);
});
