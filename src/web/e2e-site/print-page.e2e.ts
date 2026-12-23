import AxeBuilder from '@axe-core/playwright';
import { APIRequestContext, expect, Page, test as base } from '@playwright/test';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

/*
 * A recipe's print page in a browser (PP7.9, RND-008): the real page at `/lemon-tart/print`, on screen and on paper.
 * Only the recipe prints - no frame, no controls, no cook mode - the photo's switch keeps it off the paper with no
 * JavaScript at all, and the foot says where the recipe came from. In light and dark: axe, no overflow, a focus ring on
 * everything a keyboard reaches.
 */

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const GOLDEN = join(
  __dirname,
  '..',
  'projects',
  'pantrypress-site',
  'src',
  'app',
  'post',
  'golden',
);
const WIDTHS = [320, 360, 600, 900, 1280];
const MODES = ['light', 'dark'] as const;
const PRINT = '/lemon-tart/print';

const fixtures = readdirSync(GOLDEN)
  .filter((file) => file.startsWith('print.') && file.endsWith('.html'))
  .sort()
  .map((file) => ({
    name: file.slice(0, -'.html'.length),
    html: readFileSync(join(GOLDEN, file), 'utf8'),
  }));

async function servedSheet(request: APIRequestContext): Promise<string> {
  const html = await (await request.get(PRINT)).text();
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

// The page's photos have no files behind them in this run: each is answered with one transparent pixel, so a failed
// request still fails the run.
const PIXEL = Buffer.from('R0lGODlhAQABAAAAACH5BAEKAAEALAAAAAABAAEAAAICTAEAOw==', 'base64');

test.beforeEach(async ({ page }) => {
  await page.route('**/media/**', (route) =>
    route.fulfill({ status: 200, contentType: 'image/gif', body: PIXEL }),
  );
});

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  return results.violations.map(
    ({ id, nodes }) => `${id}: ${nodes.map((node) => node.target.join(' ')).join(', ')}`,
  );
}

async function overflowing(page: Page): Promise<string[]> {
  return await page.evaluate(() => {
    const root = document.documentElement;
    const found = [...document.querySelectorAll<HTMLElement>('.site, .site *')]
      .filter((element) => getComputedStyle(element).clipPath === 'none')
      .filter((element) => element.scrollWidth > element.clientWidth + 1 && element.clientWidth > 0)
      .map((element) => `${element.tagName.toLowerCase()}.${element.className}`);
    return root.scrollWidth > root.clientWidth ? ['the page', ...found] : found;
  });
}

/** Whether an element would be laid out at all, which is what a printer asks of it. */
const shown = (page: Page, selector: string) =>
  page
    .locator(selector)
    .evaluateAll((all) => all.some((element) => getComputedStyle(element).display !== 'none'));

test.describe('the print page, on screen', () => {
  test('is the recipe and the way back to it, and nothing of the site', async ({ page }) => {
    await page.goto(PRINT);
    // The card is the page, so the recipe's name is its one top-level heading.
    await expect(page.getByRole('heading', { level: 1, name: 'Lemon tart' })).toBeVisible();
    await expect(page.locator('.pps-print__note')).toBeVisible();
    await expect(page.getByRole('region', { name: 'Lemon tart' })).toBeVisible();
    // The size page data names, and everything the card carries: the ingredients, then the equipment and the notes.
    await expect(page.locator('.pps-recipe__lines li')).toHaveText([
      '1 ¼ cups all-purpose flour',
      '½ cup cold butter, cubed',
      '1 cup lemon juice',
      'zest of 2 lemons',
      '9-inch tart pan',
      'Pie weights',
      'Keeps three days in the fridge.',
    ]);
    await expect(page.locator('.pps-print__from')).toHaveText(
      'From Lemon tart — apple-pie.pantrypress.app/lemon-tart/',
    );
    // The way back to the post, which the printed sheet carries as words and the screen as a link.
    await expect(page.locator('.pps-print__from a')).toHaveAttribute(
      'href',
      'https://apple-pie.pantrypress.app/lemon-tart/',
    );
    // The frame is not the recipe: no header, no footer, no skip link, and nothing to jump to.
    for (const part of ['.pps-header', '.pps-footer', '.pps-skip']) {
      await expect(page.locator(part)).toHaveCount(0);
    }
    // Nor are the controls: the size that prints is the one page data names (ARCH-005).
    await expect(page.getByRole('button')).toHaveCount(0);
    // The photo is the only one on the page and its largest paint, so it is asked for first (RND-006).
    const photo = page.locator('.pps-recipe__photo img');
    await expect(photo).toHaveAttribute('fetchpriority', 'high');
    expect(await photo.getAttribute('loading')).toBeNull();
  });

  test('switches the photo off and on with no JavaScript at all', async ({ page }) => {
    await page.goto(PRINT);
    const photo = page.locator('.pps-recipe__photo');
    const toggle = page.getByRole('checkbox', { name: 'Include the photo' });
    await expect(toggle).toBeChecked();

    await toggle.uncheck();
    await expect(photo).toBeHidden();
    await toggle.check();
    await expect(photo).toBeVisible();
  });

  test.describe('with JavaScript off', () => {
    test.use({ javaScriptEnabled: false });

    test('still switches the photo, because the sheet reads the checkbox', async ({ page }) => {
      await page.goto(PRINT);
      const photo = page.locator('.pps-recipe__photo');
      await expect(photo).toBeVisible();
      await page.getByRole('checkbox', { name: 'Include the photo' }).uncheck();
      await expect(photo).toBeHidden();
    });

    test('is complete: the whole recipe, from a page that fetched no script', async ({ page }) => {
      await page.goto(PRINT);
      await expect(page.locator('.pps-recipe__lines li')).toHaveCount(7);
      await expect(page.locator('.pps-recipe__steps li')).toHaveCount(3);
      await expect(page.locator('.pps-recipe__disclaimer')).toBeVisible();
      await expect(page.locator('.pps-print__from')).toBeVisible();
    });
  });

  test('wakes nothing: a page for paper sends no island’s code', async ({ page }) => {
    const requested: string[] = [];
    const errors: string[] = [];
    page.on('request', (request) => requested.push(new URL(request.url()).pathname));
    page.on('console', (message) => message.type() === 'error' && errors.push(message.text()));
    page.on('pageerror', (error) => errors.push(error.message));
    await page.goto(PRINT);
    await page.waitForLoadState('networkidle');
    expect(await page.locator('[jsaction]').count()).toBe(0);
    expect(errors).toEqual([]);
  });

  for (const mode of MODES) {
    test.describe(`in ${mode} mode`, () => {
      test.use({ colorScheme: mode });

      for (const width of WIDTHS) {
        test(`passes axe and overflows nothing at ${width}px`, async ({ page }) => {
          await page.setViewportSize({ width, height: 900 });
          await page.goto(PRINT);
          expect(await violations(page)).toEqual([]);
          expect(await overflowing(page)).toEqual([]);
        });
      }

      test('shows a focus ring on the one control it writes', async ({ page }) => {
        await page.goto(PRINT);
        await page.keyboard.press('Shift');
        const toggle = page.getByRole('checkbox', { name: 'Include the photo' });
        await toggle.focus();
        const ring = await toggle.evaluate((element) => {
          const probe = document.createElement('span');
          probe.style.color = 'var(--accent-text)';
          element.parentElement!.append(probe);
          const expected = getComputedStyle(probe).color;
          probe.remove();
          const style = getComputedStyle(element);
          const color = style.outlineColor === expected ? 'accent-text' : style.outlineColor;
          return `${style.outlineStyle} ${style.outlineWidth} ${color}`;
        });
        expect(ring).toBe('solid 2px accent-text');
      });
    });
  }
});

test('is where the card’s Print link leads', async ({ page }) => {
  // The one journey into this page: the address the builder writes and the address the app serves must be the same, and
  // page data writes it with a trailing slash the route does not have.
  await page.goto('/');
  await page.getByRole('link', { name: 'Print' }).click();
  await expect(page).toHaveURL(/\/lemon-tart\/print\/?$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Lemon tart' })).toBeVisible();
  await expect(page.locator('.pps-print__from')).toBeVisible();
});

test.describe('on paper', () => {
  test.beforeEach(async ({ page }) => {
    await page.emulateMedia({ media: 'print' });
  });

  test('prints the recipe, and none of the page around it (RND-008)', async ({ page }) => {
    await page.goto(PRINT);
    expect(await shown(page, '.pps-recipe')).toBe(true);
    expect(await shown(page, '.pps-recipe__lines')).toBe(true);
    expect(await shown(page, '.pps-recipe__steps')).toBe(true);
    expect(await shown(page, '.pps-print__from')).toBe(true);
    // The switch has done its work before the paper; it is not itself printed.
    expect(await shown(page, '.pps-print__switch')).toBe(false);
  });

  test('prints the photo only while the switch says so', async ({ page }) => {
    await page.emulateMedia({ media: 'screen' });
    await page.goto(PRINT);
    await page.getByRole('checkbox', { name: 'Include the photo' }).uncheck();
    await page.emulateMedia({ media: 'print' });
    expect(await shown(page, '.pps-recipe__photo')).toBe(false);
    await page.emulateMedia({ media: 'screen' });
    await page.getByRole('checkbox', { name: 'Include the photo' }).check();
    await page.emulateMedia({ media: 'print' });
    expect(await shown(page, '.pps-recipe__photo')).toBe(true);
  });

  test('prints a step’s number in ink, not as white on a fill a printer drops', async ({
    page,
  }) => {
    await page.goto(PRINT);
    const number = await page
      .locator('.pps-recipe__steps li')
      .first()
      .evaluate((li) => {
        const style = getComputedStyle(li, '::before');
        return { background: style.backgroundColor, color: style.color, content: style.content };
      });
    const ink = await page
      .locator('.site')
      .evaluate((element) => getComputedStyle(element).getPropertyValue('--ink').trim());
    expect(number.content).toContain('counter');
    expect(number.color).not.toBe('rgb(255, 255, 255)');
    expect(['rgba(0, 0, 0, 0)', 'transparent']).toContain(number.background);
    test
      .info()
      .annotations.push({ type: 'step number', description: `${number.color} / ink ${ink}` });
  });

  test('prints a post’s recipe without its controls, its page, or cook mode’s larger type', async ({
    page,
  }) => {
    // The post page prints too: what a reader asks their browser to print is the recipe, not the site around it.
    await page.emulateMedia({ media: 'screen' });
    await page.goto('/');
    const line = page.locator('.pps-recipe__lines li').first();
    const before = await line.evaluate((li) => parseFloat(getComputedStyle(li).fontSize));
    await page.getByRole('button', { name: 'Cook mode' }).click();
    await expect(page.getByRole('button', { name: 'Cook mode' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await page.emulateMedia({ media: 'print' });
    // Cook mode is for a screen at the hob: its button is hidden on paper, and so is its effect.
    expect(
      await line.evaluate((li) => parseFloat(getComputedStyle(li).fontSize)),
    ).toBeLessThanOrEqual(before);
    expect(await shown(page, '.pps-recipe__tools')).toBe(false);
    expect(await shown(page, '.pps-post__actions')).toBe(false);
    expect(await shown(page, '.pps-slot')).toBe(false);
    expect(await shown(page, '.pps-skip')).toBe(false);
    expect(await shown(page, '.pps-recipe__lines')).toBe(true);
  });

  test('lays the recipe in one column, and keeps its parts off two sheets', async ({ page }) => {
    await page.setViewportSize({ width: 794, height: 1123 });
    await page.goto(PRINT);
    const columns = page.locator('.pps-recipe__body .pps-recipe__column');
    const [first, second] = [
      (await columns.nth(0).boundingBox())!,
      (await columns.nth(1).boundingBox())!,
    ];
    // One column: the method is under the ingredients, not beside them.
    expect(second.y).toBeGreaterThanOrEqual(first.y + first.height - 1);
    // Item by item, never the whole list: a list kept whole would push a long method to the next sheet and leave half
    // of this one empty, which is the opposite of RND-008's one or two.
    const breakInside = (selector: string) =>
      page
        .locator(selector)
        .first()
        .evaluate((el) => getComputedStyle(el).breakInside);
    for (const item of ['.pps-recipe__lines li', '.pps-recipe__steps li']) {
      expect(await breakInside(item), item).toBe('avoid');
    }
    for (const list of ['.pps-recipe__lines', '.pps-recipe__steps']) {
      expect(await breakInside(list), list).toBe('auto');
    }
  });

  test('prints light whatever mode the reader is in (PP7.4)', async ({ page }) => {
    await page.emulateMedia({ media: 'print', colorScheme: 'dark' });
    await page.goto(PRINT);
    // Light is the token sheet's own light value, read from the sheet rather than written here: a printer drops
    // backgrounds, so dark and auto hold only on a screen.
    const [ink, light, dark] = await page.locator('.site').evaluate((element) => {
      const style = getComputedStyle(element);
      return [
        style.getPropertyValue('--ink').trim(),
        style.getPropertyValue('--L-ink').trim(),
        style.getPropertyValue('--D-ink').trim(),
      ];
    });
    expect(ink).toBe(light);
    expect(ink).not.toBe(dark);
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
            await page.setViewportSize({ width, height: 900 });
            await page.setContent(
              `<!doctype html><html lang="en"><head><title>Print</title><style>${sheet}</style>` +
                `<meta name="color-scheme" content="light dark"></head><body style="margin: 0">` +
                `<div class="site"><div class="pps-frame pps-frame--bare">${html}</div></div>` +
                `</body></html>`,
            );
            for (const problem of [...(await violations(page)), ...(await overflowing(page))]) {
              found.push(`${width}px: ${problem}`);
            }
          }
          expect(found, name).toEqual([]);
        });
      }
    });
  }
});
