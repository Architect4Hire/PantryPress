import { APIRequestContext, expect, Page, test as base } from '@playwright/test';

/*
 * The token contract in a browser (PP7.4, customization spec 4.3): the style sheet the server sends, laid on a site root
 * as PP7.5's shell and PP11.5's snapshot will write it, resolves each mode in every engine, and a snapshot's own values
 * always beat the defaults - inline, or in a style block on either side of the sheet.
 */

const MARKET = {
  light: { bg: '#ffffff', ink: '#1c1c1c', accent: '#2f6b3a', 'accent-text': '#2f6b3a' },
  dark: { bg: '#131313', ink: '#ececec', accent: '#447a4e', 'accent-text': '#63906b' },
};

/** The served page's one style sheet, as readers get it. */
async function servedSheet(request: APIRequestContext): Promise<string> {
  const html = await (await request.get('/')).text();
  const hrefs = [...html.matchAll(/<link\b[^>]*rel="stylesheet"[^>]*href="([^"]+)"/g)].map(
    (m) => m[1],
  );
  expect(hrefs).toHaveLength(1);
  // The site's own sheet, on its own origin (the budget refuses any other); resolved against the page's address.
  expect(hrefs[0]).not.toMatch(/^[a-z][a-z0-9+.-]*:|^\/\//i);
  const response = await request.get(new URL(hrefs[0], 'http://site.invalid/').pathname);
  expect(response.status()).toBe(200);
  return await response.text();
}

/** The active tokens and color scheme of the site root, as the browser computes them. */
async function active(page: Page): Promise<Record<string, string>> {
  return await page.locator('.site').evaluate((root) => {
    const style = getComputedStyle(root);
    const read = (name: string): string => style.getPropertyValue(name).trim().toLowerCase();
    return {
      bg: read('--bg'),
      ink: read('--ink'),
      accent: read('--accent'),
      'accent-text': read('--accent-text'),
      scheme: style.colorScheme,
    };
  });
}

async function show(
  page: Page,
  sheet: string,
  root: string,
  before = '',
  after = '',
): Promise<void> {
  await page.setContent(
    `<!doctype html><html lang="en"><head>${before}<style>${sheet}</style>${after}</head><body>${root}</body></html>`,
  );
}

/** Each test reads the sheet the server sends afresh (the request fixture is a test's own). */
const test = base.extend<{ sheet: string }>({
  sheet: async ({ request }, use) => {
    await use(await servedSheet(request));
  },
});

for (const scheme of ['light', 'dark'] as const) {
  test.describe(`when the reader prefers ${scheme}`, () => {
    test.use({ colorScheme: scheme });

    const cases: [string, string, 'light' | 'dark'][] = [
      ['light', '<div class="site" data-mode="light"></div>', 'light'],
      ['dark', '<div class="site" data-mode="dark"></div>', 'dark'],
      ['auto', '<div class="site" data-mode="auto"></div>', scheme],
      ['no mode at all', '<div class="site"></div>', scheme],
      ['an unknown mode', '<div class="site" data-mode="sepia"></div>', 'light'],
    ];
    for (const [name, root, resolved] of cases) {
      test(`${name} resolves to the Market preset's ${resolved} tokens`, async ({
        page,
        sheet,
      }) => {
        await show(page, sheet, root);
        expect(await active(page)).toEqual({ ...MARKET[resolved], scheme: resolved });
      });
    }
  });
}

test.describe('on paper', () => {
  test.use({ colorScheme: 'dark' });

  for (const mode of ['dark', 'auto'] as const) {
    test(`${mode} prints with the light tokens, since a printer drops backgrounds`, async ({
      page,
      sheet,
    }) => {
      await show(page, sheet, `<div class="site" data-mode="${mode}"></div>`);
      await page.emulateMedia({ media: 'print' });
      expect(await active(page)).toEqual({ ...MARKET.light, scheme: 'light' });
      await page.emulateMedia({ media: 'screen' });
      expect(await active(page)).toEqual({ ...MARKET.dark, scheme: 'dark' });
    });
  }
});

test.describe('a site’s snapshot', () => {
  test.use({ colorScheme: 'dark' });

  test('wins inline, for light and shared tokens', async ({ page, sheet }) => {
    await show(
      page,
      sheet,
      '<div class="site" data-mode="light" style="--L-bg: #fafaf0; --r: 2px"></div>',
    );
    expect((await active(page))['bg']).toBe('#fafaf0');
    expect(
      await page
        .locator('.site')
        .evaluate((root) => getComputedStyle(root).getPropertyValue('--r').trim()),
    ).toBe('2px');
  });

  for (const [where, before, after] of [
    ['after the sheet', '', '<style>.site{--D-bg:#0a0a14}</style>'],
    ['before the sheet', '<style>.site{--D-bg:#0a0a14}</style>', ''],
  ] as const) {
    test(`wins in a style block ${where}, for dark tokens`, async ({ page, sheet }) => {
      await show(page, sheet, '<div class="site" data-mode="auto"></div>', before, after);
      expect((await active(page))['bg']).toBe('#0a0a14');
    });
  }

  test('reaches nothing outside the site root', async ({ page, sheet }) => {
    await show(page, sheet, '<div class="site" data-mode="dark"></div><p class="outside">x</p>');
    expect(
      await page
        .locator('.outside')
        .evaluate((p) => getComputedStyle(p).getPropertyValue('--bg').trim()),
    ).toBe('');
  });
});
