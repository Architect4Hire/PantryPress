import AxeBuilder from '@axe-core/playwright';
import { APIRequestContext, expect, Page, test as base } from '@playwright/test';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

/*
 * The reader primitives in a browser (PP7.4a): every golden file (projects/pantrypress-ui/themes/src/primitives/golden),
 * which is exactly what the server renders, laid on one page with the style sheet the site sends. In each mode: axe
 * (WCAG 2.2 AA), no overflow at the four container widths the theme skill names, and a visible focus ring on everything
 * a keyboard reaches. The root's own look (background, words) is the shell's (PP7.5); the page sets it as the shell will.
 */

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const GOLDEN = join(
  __dirname,
  '..',
  'projects',
  'pantrypress-ui',
  'themes',
  'src',
  'primitives',
  'golden',
);
const WIDTHS = [360, 600, 900, 1280];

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
  expect(hrefs[0]).not.toMatch(/^[a-z][a-z0-9+.-]*:|^\/\//i);
  const response = await request.get(new URL(hrefs[0], 'http://site.invalid/').pathname);
  expect(response.status()).toBe(200);
  return await response.text();
}

const test = base.extend<{ sheet: string }>({
  sheet: async ({ request }, use) => {
    await use(await servedSheet(request));
  },
});

/** Each state on the page's ground, or on the raised surface (a related row, a default notice, a surface card). */
async function show(
  page: Page,
  sheet: string,
  mode: 'light' | 'dark',
  width = 900,
  ground: 'bg' | 'surface' = 'bg',
): Promise<void> {
  const root =
    `box-sizing: border-box; padding: 16px; background: var(--${ground}); color: var(--ink); ` +
    `font-family: var(--f-body); font-size: var(--base); line-height: 1.65; width: ${width}px`;
  const body = fixtures
    .map(
      ({ name, html }) =>
        `<div class="fixture" data-name="${name}" style="margin-block: 24px">${html}</div>`,
    )
    .join('\n');
  await page.setContent(
    `<!doctype html><html lang="en"><head><title>Reader primitives</title><style>${sheet}</style></head>` +
      `<body style="margin: 0"><div class="site" data-mode="${mode}" style="${root}"><main>` +
      `<h1>Reader primitives</h1>${body}</main></div></body></html>`,
  );
}

test('lays out every golden state', () => {
  expect(fixtures.length).toBe(21);
});

for (const mode of ['light', 'dark'] as const) {
  test.describe(`in ${mode} mode`, () => {
    for (const ground of ['bg', 'surface'] as const) {
      test(`passes axe with no violation on ${ground}`, async ({ page, sheet }) => {
        await show(page, sheet, mode, 900, ground);
        const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
        expect(
          results.violations.map(
            ({ id, nodes }) => `${id}: ${nodes.map((n) => n.target).join(', ')}`,
          ),
        ).toEqual([]);
      });
    }

    for (const width of WIDTHS) {
      test(`overflows nothing at ${width}px`, async ({ page, sheet }) => {
        await show(page, sheet, mode, width);
        const overflowing = await page.evaluate(() =>
          [...document.querySelectorAll<HTMLElement>('.site, .fixture, .fixture *')]
            .filter(
              (element) => element.scrollWidth > element.clientWidth + 1 && element.clientWidth > 0,
            )
            .map(
              (element) =>
                element.closest('.fixture')?.getAttribute('data-name') ?? element.className,
            ),
        );
        expect([...new Set(overflowing)]).toEqual([]);
      });
    }

    test('reaches everything with the keyboard and shows each one a focus ring', async ({
      page,
      sheet,
      browserName,
    }) => {
      await show(page, sheet, mode);
      const focusable = page.locator('a[href], button, input, textarea');
      const count = await focusable.count();
      await focusable.evaluateAll((elements) =>
        elements.forEach((element, i) => element.setAttribute('data-focus', String(i))),
      );
      const focused = () => page.evaluate(() => document.activeElement?.getAttribute('data-focus'));

      // Tab order: each once, in the order read. WebKit keeps links out of it unless the reader turns them on in
      // Safari's settings, so its order is not asked here; its ring is, below.
      if (browserName !== 'webkit') {
        const order: (string | null | undefined)[] = [];
        for (let i = 0; i < count; i++) {
          await page.keyboard.press('Tab');
          order.push(await focused());
        }
        expect(order).toEqual([...Array(count).keys()].map(String));
      }

      // The ring, on each in turn, after a key press so the browser treats focus as the keyboard's.
      await page.keyboard.press('Shift');
      const missing: string[] = [];
      for (let i = 0; i < count; i++) {
        await focusable.nth(i).focus();
        const ring = await focusable.nth(i).evaluate((element) => {
          // A card's ring is drawn around the whole card, not its heading's link.
          const drawn = element.classList.contains('ppr-card__link')
            ? element.closest('.ppr-card__article')!
            : element;
          // The ring is the ink of what it sits on: the highlight's inside a highlight notice, else the links' color.
          const role = element.closest("[data-tone='highlight']") ? '--hl-ink' : '--accent-text';
          const probe = document.createElement('span');
          probe.style.color = `var(${role})`;
          drawn.parentElement!.append(probe);
          const expected = getComputedStyle(probe).color;
          probe.remove();
          const style = getComputedStyle(drawn);
          const color = style.outlineColor === expected ? 'its context' : style.outlineColor;
          return `${style.outlineStyle} ${style.outlineWidth} ${color}`;
        });
        if (ring !== 'solid 2px its context') {
          missing.push(
            `${i} ${await focusable.nth(i).evaluate((e) => e.outerHTML.slice(0, 80))}: ${ring}`,
          );
        }
      }
      expect(missing).toEqual([]);
    });
  });
}
