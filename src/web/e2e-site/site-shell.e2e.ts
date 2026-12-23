import AxeBuilder from '@axe-core/playwright';
import { APIRequestContext, expect, Page, test as base } from '@playwright/test';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

/*
 * The site's frame in a browser (PP7.5, THM-003, THM-007): the real page at `/` as the server sends it, and every golden
 * state (projects/pantrypress-site/src/app/shell/golden) laid alone on a page with the style sheet the site sends. In
 * light and dark (auto, the reader's preference): axe (WCAG 2.2 AA), landmarks, the skip link, no overflow at the four
 * container widths the theme skill names, a focus ring on everything a keyboard reaches, and the layout's breakpoints,
 * which are container queries on the site root. The header and footer never hydrate, so their code is never fetched.
 */

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const GOLDEN = join(
  __dirname,
  '..',
  'projects',
  'pantrypress-site',
  'src',
  'app',
  'shell',
  'golden',
);
const browserDir = join(__dirname, '..', 'dist', 'pantrypress-site', 'browser');
// The theme skill's four container widths, and 320, where WCAG 1.4.10 measures reflow.
const WIDTHS = [320, 360, 600, 900, 1280];
const MODES = ['light', 'dark'] as const;

const fixtures = readdirSync(GOLDEN)
  .filter((file) => file.endsWith('.html'))
  .sort()
  .map((file) => ({
    name: file.slice(0, -'.html'.length),
    html: readFileSync(join(GOLDEN, file), 'utf8'),
  }));

async function servedSheet(request: APIRequestContext): Promise<string> {
  const html = await (await request.get('/')).text();
  const hrefs = [...html.matchAll(/<link\b[^>]*rel="stylesheet"[^>]*href="([^"]+)"/g)].map(
    (m) => m[1],
  );
  expect(hrefs).toHaveLength(1);
  const response = await request.get(new URL(hrefs[0], 'http://site.invalid/').pathname);
  expect(response.status()).toBe(200);
  return await response.text();
}

const test = base.extend<{ sheet: string }>({
  sheet: async ({ request }, use) => {
    await use(await servedSheet(request));
  },
});

// The page's photos have no files behind them in this run (the post page's featured image, PP7.6): each is answered with
// one transparent pixel, so a failed request still fails the run.
const PIXEL = Buffer.from('R0lGODlhAQABAAAAACH5BAEKAAEALAAAAAABAAEAAAICTAEAOw==', 'base64');

test.beforeEach(async ({ page }) => {
  await page.route('**/media/**', (route) =>
    route.fulfill({ status: 200, contentType: 'image/gif', body: PIXEL }),
  );
});

/** One golden state alone on a page, as the site's document holds it. */
async function showGolden(page: Page, sheet: string, html: string, width: number): Promise<void> {
  await page.setViewportSize({ width, height: 800 });
  await page.setContent(
    `<!doctype html><html lang="en"><head><title>Site frame</title><style>${sheet}</style>` +
      `<meta name="color-scheme" content="light dark"></head><body style="margin: 0">${html}</body></html>`,
  );
}

async function violations(page: Page): Promise<string[]> {
  // PP7.7 retired the spike's unstyled servings buttons, so nothing in the frame's run is left out any more.
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  return results.violations.map(
    ({ id, nodes }) => `${id}: ${nodes.map((node) => node.target.join(' ')).join(', ')}`,
  );
}

async function overflowing(page: Page): Promise<string[]> {
  return await page.evaluate(() => {
    const root = document.documentElement;
    const found = [...document.querySelectorAll<HTMLElement>('.site, .site *')]
      // A clipped element (the skip link out of focus) is hidden on purpose, not overflowing.
      .filter((element) => getComputedStyle(element).clipPath === 'none')
      .filter((element) => element.scrollWidth > element.clientWidth + 1 && element.clientWidth > 0)
      .map((element) => `${element.tagName.toLowerCase()}.${element.className}`);
    return root.scrollWidth > root.clientWidth ? ['the page', ...found] : found;
  });
}

/** Each control's ring: 2px solid, in the links' color (`accent-text`), which is the ink of the ground it sits on. */
async function ringsMissing(page: Page): Promise<string[]> {
  // The frame's own controls; a page's are its components' to test (the spike's servings buttons are PP7.8's).
  const focusable = page.locator('.pps-skip, .pps-header a[href], .pps-footer a[href]');
  const count = await focusable.count();
  expect(count).toBeGreaterThan(0);
  await page.keyboard.press('Shift');
  const missing: string[] = [];
  for (let i = 0; i < count; i++) {
    await focusable.nth(i).focus();
    const ring = await focusable.nth(i).evaluate((element) => {
      const probe = document.createElement('span');
      probe.style.color = 'var(--accent-text)';
      element.parentElement!.append(probe);
      const expected = getComputedStyle(probe).color;
      probe.remove();
      const style = getComputedStyle(element);
      const color = style.outlineColor === expected ? 'accent-text' : style.outlineColor;
      const box = element.getBoundingClientRect();
      const seen = box.width > 1 && box.height > 1 ? 'seen' : 'hidden';
      return `${style.outlineStyle} ${style.outlineWidth} ${color} ${seen}`;
    });
    if (ring !== 'solid 2px accent-text seen') {
      missing.push(`${await focusable.nth(i).evaluate((e) => e.outerHTML.slice(0, 80))}: ${ring}`);
    }
  }
  return missing;
}

/** The built chunk that exports a component, found by its export, since chunk names are hashes. */
function chunkExporting(name: string): string {
  const exported = new RegExp(`export\\s*\\{[^}]*\\bas ${name}\\s*\\}`);
  const files = readdirSync(browserDir).filter(
    (file) => file.endsWith('.js') && exported.test(readFileSync(join(browserDir, file), 'utf8')),
  );
  expect(files, `one chunk exports ${name}`).toHaveLength(1);
  return files[0];
}

test('lays out every golden state', () => {
  expect(fixtures.map(({ name }) => name).sort()).toEqual([
    'shell.attributes-filtered',
    'shell.full',
    'shell.links-refused',
    'shell.long-words',
    'shell.no-badge',
    'shell.no-menus',
    'shell.no-tagline',
    'shell.other-language',
    'shell.sidebar',
    'shell.sidebar-left',
    'shell.sidebar-single',
    'shell.words-escaped',
  ]);
});

test.describe('the page, without JavaScript', () => {
  test.use({ javaScriptEnabled: false });

  test('is framed: skip link, header, main, footer, in that order, with its title and language', async ({
    page,
  }) => {
    await page.goto('/');
    await expect(page).toHaveTitle('Lemon tart with a crisp shell');
    await expect(page.locator('html')).toHaveAttribute('lang', 'en-US');
    await expect(page.locator('meta[name="color-scheme"]')).toHaveAttribute(
      'content',
      'light dark',
    );
    await expect(page.getByRole('banner')).toHaveCount(1);
    await expect(page.getByRole('main')).toHaveCount(1);
    await expect(page.getByRole('contentinfo')).toHaveCount(1);
    await expect(page.getByRole('navigation', { name: 'Site' })).toHaveCount(1);
    await expect(page.getByRole('navigation', { name: 'Footer' })).toHaveCount(1);
    await expect(page.getByRole('main').getByRole('heading', { level: 1 })).toHaveText(
      'Lemon tart',
    );
    await expect(page.getByRole('link', { name: 'Apple Pie Kitchen' })).toHaveAttribute(
      'href',
      '/',
    );
    await expect(page.getByRole('link', { name: 'Made with PantryPress' })).toHaveAttribute(
      'href',
      'https://pantrypress.app/',
    );
    const first = await page.evaluate(
      () => document.querySelector('.site a[href], .site button')?.className,
    );
    expect(first).toBe('pps-skip');
    await expect(page.locator('.site')).toHaveAttribute('data-header', 'split');
  });

  test('keeps the skip link on its own page off the root', async ({ page }) => {
    await page.goto('/lemon-tart/');
    await page.locator('.pps-skip').focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/lemon-tart\/#main$/);
    await expect(page.getByRole('main').getByRole('heading', { level: 1 })).toHaveText(
      'Lemon tart',
    );
  });
});

test.describe('the page, with JavaScript', () => {
  test('never fetches the header or footer, and logs no error', async ({ page }) => {
    const header = chunkExporting('SiteHeader');
    const footer = chunkExporting('SiteFooter');
    const requested: string[] = [];
    const errors: string[] = [];
    page.on('request', (request) => requested.push(new URL(request.url()).pathname.slice(1)));
    page.on('console', (message) => message.type() === 'error' && errors.push(message.text()));
    page.on('pageerror', (error) => errors.push(error.message));
    await page.goto('/');
    await page.waitForLoadState('networkidle');
    expect(requested).not.toContain(header);
    expect(requested).not.toContain(footer);
    expect(errors).toEqual([]);
    await expect(page.getByRole('navigation', { name: 'Site' })).toBeVisible();
  });

  test('skips past the header to the page', async ({ page, browserName }) => {
    await page.goto('/');
    if (browserName === 'webkit') {
      // WebKit keeps links out of Tab unless the reader turns them on; it still follows the link from the keyboard.
      await page.keyboard.press('Shift');
      await page.locator('.pps-skip').focus();
    } else {
      await page.keyboard.press('Tab');
    }
    const skip = page.locator('.pps-skip');
    await expect(skip).toBeFocused();
    const box = await skip.boundingBox();
    expect(box!.width).toBeGreaterThan(40);
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/#main$/);
    await page.keyboard.press('Tab');
    // The next stop is inside main (the breadcrumb's first link), never the header's menu.
    const inMain = await page.evaluate(() => document.activeElement?.closest('main') !== null);
    expect(inMain).toBe(true);
  });

  test('keeps the skip link on its own page off the root, where every file still loads', async ({
    page,
    browserName,
  }) => {
    const errors: string[] = [];
    page.on('console', (message) => message.type() === 'error' && errors.push(message.text()));
    page.on('pageerror', (error) => errors.push(error.message));
    page.on('response', (response) => response.status() >= 400 && errors.push(response.url()));
    // Without the trailing slash: once the page wakes, Angular's router writes the address without one (PP7.13a).
    await page.goto('/lemon-tart');
    await page.waitForLoadState('networkidle');
    await page.keyboard.press('Shift');
    await page.locator('.pps-skip').focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/lemon-tart#main$/);
    // The post below the root is the page the server rendered, whole, with nothing fetched for it (PP7.7).
    await expect(page.locator('.pps-recipe__lines li').first()).toHaveText(
      '1 ¼ cups all-purpose flour',
    );
    expect(errors).toEqual([]);
    test.info().annotations.push({ type: 'browser', description: browserName });
  });

  test('reaches the frame in reading order with Tab', async ({ page, browserName }) => {
    test.skip(browserName === 'webkit', 'WebKit keeps links out of Tab by default.');
    await page.goto('/');
    const stops: string[] = [];
    for (let i = 0; i < 6; i++) {
      await page.keyboard.press('Tab');
      stops.push(await page.evaluate(() => document.activeElement?.textContent?.trim() ?? ''));
    }
    expect(stops).toEqual([
      'Skip to content',
      'Apple Pie Kitchen',
      'Recipes',
      'About',
      expect.any(String),
      expect.any(String),
    ]);
  });

  for (const mode of MODES) {
    test.describe(`in ${mode} mode`, () => {
      test.use({ colorScheme: mode });

      for (const width of WIDTHS) {
        test(`passes axe and overflows nothing at ${width}px`, async ({ page }) => {
          await page.setViewportSize({ width, height: 800 });
          await page.goto('/');
          expect(await violations(page)).toEqual([]);
          expect(await overflowing(page)).toEqual([]);
        });
      }

      test('shows a focus ring on everything a keyboard reaches', async ({ page }) => {
        await page.goto('/');
        expect(await ringsMissing(page)).toEqual([]);
      });

      test('grounds the root in the mode the reader prefers (auto)', async ({ page }) => {
        await page.goto('/');
        const root = await page.evaluate(
          () => getComputedStyle(document.querySelector('.site')!).backgroundColor,
        );
        expect(root).toBe(mode === 'dark' ? 'rgb(19, 19, 19)' : 'rgb(255, 255, 255)');
      });
    });
  }

  test('lays the header out by the root’s width: menu beside the name, then under it', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto('/');
    const name = page.locator('.pps-brand');
    const nav = page.getByRole('navigation', { name: 'Site' });
    const wide = { name: (await name.boundingBox())!, nav: (await nav.boundingBox())! };
    expect(wide.nav.x).toBeGreaterThan(wide.name.x + wide.name.width);

    await page.setViewportSize({ width: 360, height: 800 });
    const narrow = { name: (await name.boundingBox())!, nav: (await nav.boundingBox())! };
    expect(narrow.nav.y).toBeGreaterThanOrEqual(narrow.name.y + narrow.name.height);
  });

  test('sets its text at the base size, and at 16px in a narrow root (spec 6.3)', async ({
    page,
  }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto('/');
    const size = () =>
      page.evaluate(() => getComputedStyle(document.querySelector('main')!).fontSize);
    expect(await size()).toBe('17px');
    await page.setViewportSize({ width: 559, height: 800 });
    expect(await size()).toBe('16px');
    await page.setViewportSize({ width: 560, height: 800 });
    expect(await size()).toBe('17px');
  });

  test('fills the window, with the footer at its foot', async ({ page }) => {
    // The window must be taller than the page for this to mean anything: the post grows with each prompt (PP7.7), so
    // the window is measured from the page rather than fixed.
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto('/');
    const height = Math.ceil(await page.evaluate(() => document.body.scrollHeight)) + 400;
    await page.setViewportSize({ width: 1280, height });
    const footer = (await page.getByRole('contentinfo').boundingBox())!;
    expect(Math.round(footer.y + footer.height)).toBe(height);
  });
});

test.describe('the golden states', () => {
  for (const mode of MODES) {
    test.describe(`in ${mode} mode`, () => {
      test.use({ colorScheme: mode });

      for (const { name, html } of fixtures) {
        test(`${name} passes axe and overflows nothing at every width`, async ({ page, sheet }) => {
          const found: string[] = [];
          for (const width of WIDTHS) {
            await showGolden(page, sheet, html, width);
            for (const problem of [...(await violations(page)), ...(await overflowing(page))]) {
              found.push(`${width}px: ${problem}`);
            }
          }
          expect(found).toEqual([]);
        });
      }

      test('show a focus ring on everything a keyboard reaches', async ({ page, sheet }) => {
        const found: string[] = [];
        for (const { name, html } of fixtures) {
          await showGolden(page, sheet, html, 1280);
          for (const problem of await ringsMissing(page)) {
            found.push(`${name}: ${problem}`);
          }
        }
        expect(found).toEqual([]);
      });
    });
  }

  test('place the sidebar by data-layout: right, left, or none, and below the page under 860px', async ({
    page,
    sheet,
  }) => {
    const html = (name: string) => fixtures.find((fixture) => fixture.name === name)!.html;
    const aside = page.getByRole('complementary', { name: 'Sidebar' });
    const boxes = async () => ({
      main: (await page.getByRole('main').boundingBox())!,
      aside: (await aside.boundingBox())!,
    });

    // Right: the Market preset's, and what no attribute means.
    for (const width of [1280, 860]) {
      await showGolden(page, sheet, html('shell.sidebar'), width);
      const wide = await boxes();
      expect(Math.round(wide.aside.width), `${width}px`).toBe(280);
      expect(wide.aside.x, `${width}px`).toBeGreaterThan(wide.main.x + wide.main.width);
      expect(Math.round(wide.aside.y)).toBe(Math.round(wide.main.y));
    }

    // Left: beside the page, before it.
    await showGolden(page, sheet, html('shell.sidebar-left'), 1280);
    const left = await boxes();
    expect(Math.round(left.aside.width)).toBe(280);
    expect(left.aside.x + left.aside.width).toBeLessThan(left.main.x);
    expect(Math.round(left.aside.y)).toBe(Math.round(left.main.y));

    // Single: no sidebar, and the page takes the width.
    await showGolden(page, sheet, html('shell.sidebar-single'), 1280);
    await expect(aside).toBeHidden();

    // Under 860px: after the page, whichever side it takes when wide.
    for (const name of ['shell.sidebar', 'shell.sidebar-left']) {
      for (const width of [859, 600]) {
        await showGolden(page, sheet, html(name), width);
        const narrow = await boxes();
        expect(narrow.aside.y, `${name} at ${width}px`).toBeGreaterThanOrEqual(
          narrow.main.y + narrow.main.height,
        );
      }
    }
  });
});
