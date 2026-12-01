import AxeBuilder from '@axe-core/playwright';
import { expect, Page, Route, test } from '@playwright/test';
import { PHONE, phoneProblems } from './phone';

/*
 * Your name in a browser (PP5.19b, POST-004), with the gateway and the API stood in for at the network: reaching the
 * screen from the account menu, setting a name, reading it back, removing it, a name the API refuses, and axe with
 * contrast on in both modes. What a name may be is the API's to decide and is proven in its tests; here only what the
 * screen does with each answer is.
 */

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const MODES = ['light', 'dark'] as const;
const VIEW = {
  accountId: '7f1f5c9a-1d2b-4c3d-9e4f-5a6b7c8d9e0f',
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
};

interface Api {
  /** The name the account holds, as the API would answer it. */
  name: string | null;
  /** What the next save answers instead of keeping the name. */
  refuse: 'none' | 'validation' | 'changed-elsewhere' | 'offline' | 'signed-out' | 'limited';
  readonly writes: (string | null)[];
  readonly keys: (string | null)[];
  /** Whether the gateway still has a session; a profile call that answers 401 has already lost it. */
  signedIn: boolean;
}

async function standIn(page: Page, api: Partial<Api> = {}): Promise<Api> {
  const state: Api = { name: null, refuse: 'none', writes: [], keys: [], signedIn: true, ...api };
  const json = (route: Route, status: number, body?: unknown) =>
    route.fulfill({
      status,
      contentType: status >= 400 ? 'application/problem+json' : 'application/json',
      body: body === undefined ? '' : JSON.stringify(body),
    });
  await page.route('**/api/v1/**', async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname.replace('/api/v1/', '');

    if (request.method() === 'GET' && path === 'account/session') {
      return state.signedIn
        ? json(route, 200, { ...VIEW, stage: 'complete' })
        : json(route, 401, {
            status: 401,
            code: 'session-ended',
            title: 'Your session has ended. Please sign in again.',
          });
    }
    if (request.method() === 'DELETE' && path === 'account/session') {
      return route.fulfill({ status: 204 });
    }
    if (path === 'sites') {
      return json(route, 200, { items: [APPLE], nextCursor: null });
    }
    if (path === 'account/profile') {
      if (request.method() === 'GET') {
        return json(route, 200, { displayName: state.name });
      }
      const body = JSON.parse(request.postData() ?? 'null') as { displayName?: string | null };
      const wanted = body.displayName ?? null;
      state.writes.push(wanted);
      state.keys.push(request.headers()['idempotency-key'] ?? null);
      switch (state.refuse) {
        case 'validation':
          return json(route, 400, {
            status: 400,
            code: 'validation-failed',
            title: 'Check the details and try again.',
            errors: { displayName: ['Take out the line breaks and hidden characters.'] },
          });
        case 'changed-elsewhere':
          // Only the first save of a press meets it; sending the same name again settles it.
          state.refuse = 'none';
          return json(route, 409, {
            status: 409,
            code: 'changed-elsewhere',
            title: 'Your account changed just now. Send it again.',
          });
        case 'offline':
          return route.abort('failed');
        case 'signed-out':
          // The session is gone, so the gateway's own check answers the same from here on.
          state.signedIn = false;
          return json(route, 401, {
            status: 401,
            code: 'session-ended',
            title: 'Your session has ended. Please sign in again.',
          });
        case 'limited':
          return route.fulfill({
            status: 429,
            contentType: 'application/problem+json',
            headers: { 'Retry-After': '60' },
            body: JSON.stringify({
              status: 429,
              code: 'too-many-requests',
              title: 'Too many requests. Please wait a minute and try again.',
            }),
          });
        default:
          state.name = wanted;
          return json(route, 200, { displayName: wanted });
      }
    }
    return json(route, 404, { status: 404, code: 'not-found', title: "We couldn't find that." });
  });
  return state;
}

/** A notice by the words it carries; `announce` says them twice over, so the notice itself is what is asked for. */
function notice(page: Page, text: string) {
  return page.locator('pp-notice').filter({ hasText: text }).first();
}

/** The name box by the hook the screen gives it, so neither the progress bar nor the question answers to it. */
function box(page: Page) {
  return page.locator('input[data-field="displayName"]');
}

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  return results.violations.map(
    (violation) =>
      `${violation.id}: ${violation.nodes.map((node) => node.target.join(' ')).join(', ')}`,
  );
}

test('reaches Your name from the account menu by keyboard, and saves a name as it was typed', async ({
  page,
}) => {
  const api = await standIn(page);
  await page.goto('/dashboard');
  await expect(page.getByRole('heading', { level: 1, name: 'Your sites' })).toBeVisible();

  const menu = page.getByRole('button', { name: 'Account' });
  await menu.focus();
  await page.keyboard.press('Enter');
  await expect(menu).toHaveAttribute('aria-expanded', 'true');
  const link = page.getByRole('link', { name: 'Your name' });
  await expect(link).toBeVisible();
  await link.click();

  await expect(page).toHaveURL(/\/dashboard\/account$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Your name' })).toBeFocused();
  // Where the name shows is said before anything is saved, and no address is offered as a name.
  await expect(page.getByText('on every blog you write for')).toBeVisible();
  // The name says the box is the person's own and that it may be left out; nothing says an address.
  await expect(
    page.getByRole('textbox', { name: 'Your name (optional)', exact: true }),
  ).toBeVisible();
  await expect(box(page)).toHaveValue('');
  await expect(box(page)).not.toHaveAttribute('placeholder', /./);
  // The screen offers no address as a name; the menu's "Signed in as …" is identity, and is not on the screen.
  await expect(page.locator('main').getByText(VIEW.email)).toHaveCount(0);

  await box(page).fill('  Robin  Baker ');
  await page.getByRole('button', { name: 'Save' }).click();
  await expect(notice(page, 'Your name is saved.')).toBeVisible();
  expect(api.writes).toEqual(['  Robin  Baker ']);
  // No idempotency key: this is a press, not a retried write (PP5.19a).
  expect(api.keys).toEqual([null]);

  // Read back on a new document, exactly as it was typed.
  await page.reload();
  await expect(box(page)).toHaveValue('  Robin  Baker ');
  // And the menu marks where the reader is.
  await page.getByRole('button', { name: 'Account' }).click();
  await expect(page.getByRole('link', { name: 'Your name' })).toHaveAttribute(
    'aria-current',
    'page',
  );
});

test('empties the box to go back to having no name', async ({ page }) => {
  const api = await standIn(page, { name: 'Robin Baker' });
  await page.goto('/dashboard/account');
  await expect(box(page)).toHaveValue('Robin Baker');

  await box(page).fill('');
  await page.getByRole('button', { name: 'Save' }).click();

  await expect(notice(page, 'Your name has been removed.')).toBeVisible();
  await expect(page.getByText("You don't have a name yet")).toBeVisible();
  expect(api.writes).toEqual([null]);
});

test("shows the API's words under the box for a name it will not keep, and keeps what was typed", async ({
  page,
}) => {
  await standIn(page, { name: 'Robin Baker', refuse: 'validation' });
  await page.goto('/dashboard/account');

  await box(page).fill('Robin\tBaker');
  await page.getByRole('button', { name: 'Save' }).click();

  await expect(
    page.getByText('Take out the line breaks and hidden characters.').first(),
  ).toBeVisible();
  await expect(box(page)).toHaveValue('Robin\tBaker');
  await expect(box(page)).toBeFocused();
});

test('sends the same name again when the account changed in that moment', async ({ page }) => {
  const api = await standIn(page, { refuse: 'changed-elsewhere' });
  await page.goto('/dashboard/account');

  await box(page).fill('Robin Baker');
  await page.getByRole('button', { name: 'Save' }).click();

  await expect(notice(page, 'Your name is saved.')).toBeVisible();
  expect(api.writes).toEqual(['Robin Baker', 'Robin Baker']);
});

test('asks before leaving with a name that is not saved, and staying keeps it', async ({
  page,
}) => {
  await standIn(page);
  await page.goto('/dashboard/account');
  await box(page).fill('Robin B');

  await page
    .getByRole('navigation', { name: 'Dashboard' })
    .getByRole('link', { name: 'Your sites' })
    .click();

  const question = page.getByRole('alertdialog', { name: "Your name isn't saved yet" });
  await expect(question).toBeVisible();
  await question.getByRole('button', { name: 'Stay on this page' }).click();
  await expect(question).toBeHidden();
  await expect(page).toHaveURL(/\/dashboard\/account$/);
  await expect(box(page)).toHaveValue('Robin B');

  await page
    .getByRole('navigation', { name: 'Dashboard' })
    .getByRole('link', { name: 'Your sites' })
    .click();
  await page.getByRole('alertdialog').getByRole('button', { name: 'Leave anyway' }).click();
  await expect(page).toHaveURL(/\/dashboard$/);
});

test('keeps the typed name when the save cannot be sent at all', async ({ page }) => {
  await standIn(page, { refuse: 'offline' });
  await page.goto('/dashboard/account');

  await box(page).fill('Robin Baker');
  await page.getByRole('button', { name: 'Save' }).click();

  await expect(notice(page, "We couldn't reach PantryPress")).toBeVisible();
  await expect(box(page)).toHaveValue('Robin Baker');
});

test('sends a caller whose session has ended to sign in, with the way back', async ({ page }) => {
  await standIn(page, { refuse: 'signed-out' });
  await page.goto('/dashboard/account');

  await box(page).fill('Robin Baker');
  await page.getByRole('button', { name: 'Save' }).click();

  // Straight to sign in: the leave question never stands in the way of a session that can save nothing.
  await expect(page).toHaveURL('/sign-in?next=%2Fdashboard%2Faccount&reason=signed-out');
  await expect(page.getByRole('alertdialog')).toHaveCount(0);
});

test('says to wait when too many saves have been sent', async ({ page }) => {
  await standIn(page, { refuse: 'limited' });
  await page.goto('/dashboard/account');

  await box(page).fill('Robin Baker');
  await page.getByRole('button', { name: 'Save' }).click();

  await expect(
    notice(page, 'Too many requests. Please wait a minute and try again.'),
  ).toBeVisible();
  await expect(box(page)).toHaveValue('Robin Baker');
});

for (const mode of MODES) {
  test.describe(`axe, contrast included, in ${mode} mode`, () => {
    test.beforeEach(async ({ page }) => {
      await page.emulateMedia({ colorScheme: mode });
    });

    test('over the screen with a name, with none, refused, and asking to leave', async ({
      page,
    }) => {
      const api = await standIn(page, { name: 'Robin Baker' });
      await page.goto('/dashboard/account');
      await expect(box(page)).toHaveValue('Robin Baker');
      expect(await violations(page)).toEqual([]);

      api.refuse = 'validation';
      await box(page).fill('Robin\tBaker');
      await page.getByRole('button', { name: 'Save' }).click();
      await expect(
        page.getByText('Take out the line breaks and hidden characters.').first(),
      ).toBeVisible();
      expect(await violations(page)).toEqual([]);

      await page
        .getByRole('navigation', { name: 'Dashboard' })
        .getByRole('link', { name: 'Your sites' })
        .click();
      await expect(page.getByRole('alertdialog')).toBeVisible();
      expect(await violations(page)).toEqual([]);
      await page.getByRole('button', { name: 'Stay on this page' }).click();
      await expect(page.getByRole('alertdialog')).toBeHidden();

      api.refuse = 'none';
      await box(page).fill('');
      await page.getByRole('button', { name: 'Save' }).click();
      await expect(page.getByText("You don't have a name yet")).toBeVisible();
      expect(await violations(page)).toEqual([]);
    });

    test('over the screen when the name could not be read', async ({ page }) => {
      await standIn(page);
      await page.route('**/api/v1/account/profile', (route) =>
        route.request().method() === 'GET'
          ? route.fulfill({
              status: 503,
              contentType: 'application/problem+json',
              body: JSON.stringify({
                status: 503,
                code: 'unexpected-error',
                title: 'Something went wrong on our side. Please try again in a moment.',
              }),
            })
          : route.fallback(),
      );
      await page.goto('/dashboard/account');

      await expect(notice(page, "We couldn't read your name")).toBeVisible();
      expect(await violations(page)).toEqual([]);
    });
  });
}

test.describe('on a phone', () => {
  test.skip(({ browserName }) => browserName !== 'chromium', 'Device emulation is Chromium-only.');
  test.use(PHONE);

  test('reaches Your name from the menu, which closes behind it, and fits the screen', async ({
    page,
  }) => {
    await standIn(page, { name: 'Robin Baker' });
    await page.goto('/dashboard');
    await expect(page.getByRole('heading', { level: 1, name: 'Your sites' })).toBeVisible();

    const button = page.getByRole('button', { name: 'Menu' });
    await button.tap();
    const menu = page.getByRole('dialog', { name: 'Menu' });
    await menu.getByRole('link', { name: 'Your name' }).tap();

    // The drawer closes before the move, so focus goes on to the new screen's heading.
    await expect(menu).toBeHidden();
    await expect(page).toHaveURL(/\/dashboard\/account$/);
    await expect(page.getByRole('heading', { level: 1, name: 'Your name' })).toBeFocused();
    await expect(box(page)).toHaveValue('Robin Baker');
    expect(await phoneProblems(page)).toEqual([]);
    expect(await violations(page)).toEqual([]);
  });
});
