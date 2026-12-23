import AxeBuilder from '@axe-core/playwright';
import { APIRequestContext, expect, Page, test as base } from '@playwright/test';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

/*
 * The post page in a browser (PP7.6, RND-001, SEO-004): the real page at `/` as the server sends it, and every golden
 * state (projects/pantrypress-site/src/app/post/golden) inside the site's frame with the style sheet the site sends. In
 * light and dark: axe (WCAG 2.2 AA), no overflow at 320 to 1280px, a focus ring on everything a keyboard reaches. Jump
 * to recipe lands on the card and stays on its page; the featured image is asked for first; the top of the post, its
 * words, and everything the card shows around its controls never hydrate, so their code is never fetched (PP7.7), while
 * the controls themselves switch the sizes page data already holds and turn cook mode on (PP7.8).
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
const browserDir = join(__dirname, '..', 'dist', 'pantrypress-site', 'browser');
const WIDTHS = [320, 360, 600, 900, 1280];
const MODES = ['light', 'dark'] as const;

// The print page's own states share this folder and have a run of their own (print-page.e2e.ts).
const fixtures = readdirSync(GOLDEN)
  .filter((file) => file.startsWith('post.') && file.endsWith('.html'))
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

/** One golden state's `main`, in the site's frame, as the page's document holds it. Photos and videos load nothing. */
async function showGolden(page: Page, sheet: string, html: string, width: number): Promise<void> {
  await page.route(/youtube-nocookie|vimeo/, (route) => route.abort());
  await page.setViewportSize({ width, height: 900 });
  await page.setContent(
    `<!doctype html><html lang="en"><head><title>Post</title><style>${sheet}</style>` +
      `<meta name="color-scheme" content="light dark"></head><body style="margin: 0">` +
      `<div class="site"><div class="pps-frame"><div class="pps-wrap pps-body">${html}</div></div></div>` +
      `</body></html>`,
  );
}

async function violations(page: Page): Promise<string[]> {
  // PP7.7 retired the spike's unstyled servings buttons, so nothing on the page is left out of this run any more.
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

/**
 * Each of the post's own controls shows a 2px solid ring in the links' color (the ink of the ground it sits on). The
 * card's buttons are in it too (PP7.8), pressed ones included: a pressed toggle is an `accent` fill, which is the one
 * ground on the card where the ring has to be measured rather than assumed.
 */
async function ringsMissing(page: Page): Promise<string[]> {
  const focusable = page.locator('.pps-post a[href], .pps-post button');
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
      return `${style.outlineStyle} ${style.outlineWidth} ${color}`;
    });
    if (ring !== 'solid 2px accent-text') {
      missing.push(`${await focusable.nth(i).evaluate((e) => e.outerHTML.slice(0, 80))}: ${ring}`);
    }
  }
  return missing;
}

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
    'post.card-anchor-refused',
    'post.card-groups',
    'post.card-metric',
    'post.card-plain',
    'post.card-unscaled',
    'post.decorative-image',
    'post.every-block',
    'post.full',
    'post.jump-without-card',
    'post.long-words',
    'post.other-language',
    'post.print-refused',
    'post.without-recipe',
    'post.words-escaped',
  ]);
});

test.describe('the post, without JavaScript', () => {
  test.use({ javaScriptEnabled: false });

  test('is complete: breadcrumb, header, image, body, and the whole card', async ({ page }) => {
    await page.goto('/');
    const article = page.getByRole('main').getByRole('article');
    const crumbs = article.getByRole('navigation', { name: 'Breadcrumb' });
    await expect(crumbs.getByRole('listitem')).toHaveText(['Home', 'Desserts', 'Lemon tart']);
    await expect(crumbs.getByRole('link')).toHaveCount(2);
    await expect(crumbs.locator('[aria-current="page"]')).toHaveText('Lemon tart');
    await expect(article.getByRole('heading', { level: 1 })).toHaveText('Lemon tart');
    await expect(article.locator('.pps-post__byline')).toHaveText(
      'By Robin Baker Published December 1, 2026 Updated December 8, 2026',
    );
    // The card shows the post's featured image again (PP6.1b), so the hero is named by its place.
    await expect(article.locator('.pps-post__hero img')).toHaveAttribute(
      'alt',
      'A slice of lemon tart on a blue plate',
    );
    await expect(article.getByRole('heading', { level: 2, name: 'The shell' })).toBeVisible();
    const card = article.getByRole('region', { name: 'Lemon tart' });
    await expect(card).toHaveAttribute('id', 'recipe-1');
    // RND-003: the card is whole at its no-JS default - 1× as written - with no arithmetic anywhere on the page.
    await expect(card.locator('.pps-recipe__times .pps-recipe__fact')).toHaveText([
      'Prep30 min',
      'Cook40 min',
      'Chill2 hr',
      'Total3 hr 10 min',
      'Makes 8 servings',
    ]);
    await expect(card.getByRole('heading', { level: 3, name: 'Ingredients' })).toHaveAttribute(
      'id',
      'recipe-1-ingredients',
    );
    await expect(card.locator('.pps-recipe__lines li')).toHaveText([
      '1 ¼ cups all-purpose flour',
      '½ cup cold butter, cubed',
      '1 cup lemon juice',
      'zest of 2 lemons',
      '9-inch tart pan',
      'Pie weights',
      'Keeps three days in the fridge.',
    ]);
    await expect(card.locator('.pps-recipe__steps li')).toHaveText([
      'Rub the butter into the flour, add a little ice water, and chill the dough for 30 minutes.',
      'Line the pan and bake the shell at 375°F for 15 minutes.',
      'Whisk the filling, pour it in, and bake at 325°F until just set, about 25 minutes.',
    ]);
    // RND-004, RCP-006: only what the blogger entered, and never without the disclaimer.
    await expect(card.locator('.pps-recipe__nutrient')).toHaveText([
      'Serving size1 slice',
      'Calories320 kcal',
      'Fat14.5 g',
      'Sodium180 mg',
    ]);
    await expect(card.locator('.pps-recipe__disclaimer')).toHaveText(
      'Nutrition is per serving, shown exactly as it was entered. Diet and allergen labels ' +
        "are the author's own. PantryPress does not work them out or check them.",
    );
    await expect(card.getByRole('link', { name: 'Print' })).toHaveAttribute(
      'href',
      '/lemon-tart/print/',
    );
  });

  for (const path of ['/', '/lemon-tart/']) {
    test(`jumps to the recipe and stays on its page at ${path}`, async ({ page }) => {
      await page.goto(path);
      await page.getByRole('link', { name: 'Jump to recipe' }).click();
      await expect(page).toHaveURL(new RegExp(`${path.replace(/\//g, '\\/')}#recipe-1$`));
      await expect(page.getByRole('region', { name: 'Lemon tart' })).toBeInViewport();
    });
  }
});

test.describe('the post, with JavaScript', () => {
  test('never fetches the top of the post or its words, and logs no error', async ({ page }) => {
    const head = chunkExporting('PostHead');
    const body = chunkExporting('BodyHtml');
    const requested: string[] = [];
    const errors: string[] = [];
    page.on('request', (request) => requested.push(new URL(request.url()).pathname.slice(1)));
    page.on('console', (message) => message.type() === 'error' && errors.push(message.text()));
    page.on('pageerror', (error) => errors.push(error.message));
    await page.goto('/');
    await page.waitForLoadState('networkidle');
    expect(requested).not.toContain(head);
    expect(requested).not.toContain(body);
    expect(errors).toEqual([]);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lemon tart');
  });

  // ARCH-008, PP7.6, PP7.7: the browser is handed page data without the body's HTML or any card, because both render in
  // `hydrate never`. If either were ever created in the browser rather than kept, it would be written empty: so the page
  // must hold exactly the server's words once it has woken.
  test('keeps every word of the body and the card the server rendered, after hydrating and after the island wakes', async ({
    page,
    request,
  }) => {
    const sent = await (await request.get('/')).text();
    const parts = [...sent.matchAll(/<div class="pps-prose">([\s\S]*?)<\/div>/g)].map((m) => m[1]);
    expect(parts.length).toBeGreaterThan(1);
    const shown = () =>
      page.locator('.pps-prose').evaluateAll((all) => all.map((part) => part.innerHTML));

    await page.goto('/');
    await page.waitForLoadState('networkidle');
    expect(await shown()).toEqual(parts);

    await expect(page.getByRole('heading', { level: 2, name: 'The shell' })).toBeVisible();
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lemon tart');
    // The card's static parts survive hydration, though the page data handed over holds none of their words (PP7.7).
    await expect(page.locator('.pps-recipe__disclaimer')).toHaveCount(1);
    await expect(page.locator('.pps-recipe__lines li').first()).toHaveText(
      '1 ¼ cups all-purpose flour',
    );
    // And they survive the island waking beside them (PP7.8).
    await page.getByRole('button', { name: /2×/ }).click();
    await expect(page.locator('.pps-recipe__lines li').first()).toHaveText(
      '2 ½ cups all-purpose flour',
    );
    await page.waitForLoadState('networkidle');
    expect(await shown()).toEqual(parts);
    await expect(page.locator('.pps-recipe__disclaimer')).toHaveCount(1);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Lemon tart');
  });

  // RND-003: every size and unit system was worked out when page data was built; the page only shows another one.
  test('switches size and units between what page data already holds, and keeps the other choice', async ({
    page,
  }) => {
    await page.goto('/');
    const lines = page.locator('.pps-recipe__lines li');
    const size = (name: RegExp) =>
      page.getByRole('group', { name: 'Size' }).getByRole('button', { name });
    const units = (name: RegExp) =>
      page.getByRole('group', { name: 'Units' }).getByRole('button', { name });

    await size(/2×/).click();
    await expect(lines.first()).toHaveText('2 ½ cups all-purpose flour');
    await expect(page.locator('.pps-recipe__times .pps-recipe__fact').last()).toHaveText(
      'Makes 16 servings',
    );

    await units(/Metric/).click();
    await expect(size(/2×/)).toHaveAttribute('aria-pressed', 'true');
    await expect(lines.first()).toHaveText('300 g all-purpose flour (rounded)');
    // Steps never scale; only their temperatures convert (RCP-005).
    await expect(page.locator('.pps-recipe__steps li').nth(1)).toContainText('190°C');

    await size(/½×/).click();
    await expect(units(/Metric/)).toHaveAttribute('aria-pressed', 'true');
    await expect(lines.first()).toHaveText('75 g all-purpose flour (rounded)');
  });

  test('turns cook mode on, and promises the screen only where the browser has a lock', async ({
    page,
    browserName,
  }) => {
    await page.goto('/');
    // Whether this browser really grants a screen lock, asked of the browser rather than assumed: headless Chromium has
    // the API and refuses the lock, which is the case "Screen stays on" must not claim.
    const granted = await page.evaluate(async () => {
      if (!('wakeLock' in navigator)) {
        return false;
      }
      try {
        const lock = await navigator.wakeLock.request('screen');
        await lock.release();
        return true;
      } catch {
        return false;
      }
    });
    const cook = page.getByRole('button', { name: 'Cook mode' });
    const line = page.locator('.pps-recipe__lines li').first();
    const before = await line.evaluate((li) => parseFloat(getComputedStyle(li).fontSize));

    await cook.click();
    await expect(cook).toHaveAttribute('aria-pressed', 'true');
    // Cook mode is always worth pressing: the recipe is set larger whether or not a wake lock can be had, and far
    // enough larger to be worth it at arm's length (the floor is a phone's 16px root).
    expect(
      await line.evaluate((li) => parseFloat(getComputedStyle(li).fontSize)),
    ).toBeGreaterThanOrEqual(20);
    // The status region is always in the page, so a screen reader has it before it has words; only its words come and
    // go, and they come only when a lock is really held.
    const awake = page.locator('.pps-recipe__awake');
    await expect(awake).toHaveCount(1);
    await expect(awake).toHaveText(granted ? 'Screen stays on' : '');
    test.info().annotations.push({ type: 'wake lock', description: `${browserName}: ${granted}` });

    await cook.click();
    await expect(cook).toHaveAttribute('aria-pressed', 'false');
    await expect(awake).toHaveText('');
    expect(await line.evaluate((li) => parseFloat(getComputedStyle(li).fontSize))).toBe(before);
  });

  test('asks for the featured image first, never lazily', async ({ page }) => {
    await page.goto('/');
    const hero = page.locator('.pps-post__hero img');
    await expect(hero).toHaveAttribute('fetchpriority', 'high');
    expect(await hero.getAttribute('loading')).toBeNull();
    await expect(hero).toHaveAttribute('width', '1600');
    await expect(hero).toHaveAttribute('height', '1067');
  });

  test('jumps to the recipe from the keyboard', async ({ page }) => {
    await page.goto('/lemon-tart');
    await page.keyboard.press('Shift');
    await page.getByRole('link', { name: 'Jump to recipe' }).focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/lemon-tart#recipe-1$/);
    await expect(page.getByRole('region', { name: 'Lemon tart' })).toBeInViewport();
  });

  for (const mode of MODES) {
    test.describe(`in ${mode} mode`, () => {
      test.use({ colorScheme: mode });

      for (const width of WIDTHS) {
        test(`passes axe and overflows nothing at ${width}px`, async ({ page }) => {
          await page.setViewportSize({ width, height: 900 });
          await page.goto('/');
          expect(await violations(page)).toEqual([]);
          expect(await overflowing(page)).toEqual([]);
        });
      }

      test('shows a focus ring on everything a keyboard reaches', async ({ page }) => {
        await page.goto('/');
        expect(await ringsMissing(page)).toEqual([]);
      });
    });
  }

  test('sets its title by the root’s width and its text in the column', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await page.goto('/');
    const title = page.getByRole('heading', { level: 1 });
    expect(await title.evaluate((h) => getComputedStyle(h).fontSize)).toBe('50px');
    const article = (await page.getByRole('article').boundingBox())!;
    expect(Math.round(article.width)).toBe(720);
    await page.setViewportSize({ width: 360, height: 900 });
    expect(await title.evaluate((h) => getComputedStyle(h).fontSize)).toBe('30px');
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

  test('lays out every block the renderer writes', async ({ page, sheet }) => {
    const every = fixtures.find(({ name }) => name === 'post.every-block')!;
    await showGolden(page, sheet, every.html, 1280);
    const tip = page.locator('aside.tip');
    expect(await tip.evaluate((a) => getComputedStyle(a).backgroundColor)).toBe(
      await page.evaluate(() => {
        const probe = document.createElement('span');
        probe.style.color = 'var(--surface)';
        document.querySelector('.site')!.append(probe);
        const color = getComputedStyle(probe).color;
        probe.remove();
        return color;
      }),
    );
    const video = (await page.locator('figure.video iframe').boundingBox())!;
    expect(Math.round(video.width)).toBe(720);
    expect(Math.round(video.height)).toBe(405);
    const gallery = page.locator('figure.gallery img');
    const [first, second] = [
      (await gallery.nth(0).boundingBox())!,
      (await gallery.nth(1).boundingBox())!,
    ];
    expect(Math.round(first.y)).toBe(Math.round(second.y));
    expect(second.x).toBeGreaterThan(first.x + first.width);
    const link = page.locator('.pps-prose a').first();
    expect(await link.evaluate((a) => getComputedStyle(a).textDecorationLine)).toBe('underline');
  });
});
