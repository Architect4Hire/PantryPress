import AxeBuilder from '@axe-core/playwright';
import { expect, Locator, Page, test } from '@playwright/test';

/*
 * The block editor in a browser (PP5.7, POST-001, POST-002), on its development sandbox (`/editor-sandbox`), before the
 * post screen (PP5.11) hosts it: typing with the Markdown shortcuts and the keys, the toolbar by keyboard alone, adding
 * a link through its dialog, photos, galleries, lists, callouts, and videos (PP5.8, PP5.9), a post it cannot hold, no
 * inline style, and axe with contrast on in both
 * modes. What the editor gives back is read from the sandbox's printout. A screen reader, an IME, and a phone are
 * still manual checks.
 */

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

interface Json {
  readonly type: string;
  readonly attrs?: Record<string, unknown>;
  readonly marks?: readonly Json[];
  readonly content?: readonly Json[];
  readonly text?: string;
}

async function open(page: Page, query = ''): Promise<Locator> {
  await page.goto(`/editor-sandbox${query}`);
  await expect(page.getByRole('heading', { level: 1, name: 'Block editor sandbox' })).toBeVisible();
  const box = page.getByRole('textbox', { name: 'Post' });
  await expect(box).toBeVisible();
  return box;
}

async function given(page: Page): Promise<readonly Json[]> {
  const text = await page.getByTestId('document').textContent();
  const document = JSON.parse(text ?? 'null') as { doc: Json } | string;
  return typeof document === 'string' ? [] : (document.doc.content ?? []);
}

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG).include('main').analyze();
  return results.violations.map(
    (violation) =>
      `${violation.id}: ${violation.nodes.map((node) => node.target.join(' ')).join(', ')}`,
  );
}

const toolbar = (page: Page) => page.getByRole('toolbar', { name: 'Formatting' });

test.describe('axe, contrast included', () => {
  for (const mode of ['light', 'dark'] as const) {
    test(`passes with every block in ${mode} mode, a selection made`, async ({ page }) => {
      const box = await open(page, `?doc=every&mode=${mode}`);
      await expect(page.locator('html')).toHaveAttribute('data-mode', mode);
      await box.getByText('deep-dish').dblclick();
      await expect(toolbar(page).getByRole('button', { name: 'Bold' })).toHaveAttribute(
        'aria-pressed',
        'true',
      );
      expect(await violations(page)).toEqual([]);
    });

    test(`passes read-only and with a post it cannot hold, in ${mode} mode`, async ({ page }) => {
      await open(page, `?doc=unreadable&mode=${mode}`);
      await expect(page.getByText("This post can't be changed here yet")).toBeVisible();
      expect(await violations(page)).toEqual([]);
    });
  }
});

test('writes headings, bold, and italic from the Markdown shortcuts and the keys', async ({
  page,
}) => {
  const box = await open(page, '?doc=empty');
  await expect(box.locator('p[data-placeholder="Start writing…"]')).toBeVisible();
  await box.click();

  await page.keyboard.type('## Apple pie');
  await page.keyboard.press('Enter');
  await page.keyboard.type('A **flaky** crust and *tart* apples. ');
  await page.keyboard.press('ControlOrMeta+b');
  await page.keyboard.type('Bake');
  await page.keyboard.press('ControlOrMeta+b');
  await page.keyboard.type(' it.');
  await page.keyboard.press('Enter');
  await page.keyboard.type('Serve it warm.');

  await expect
    .poll(() => given(page))
    .toEqual([
      { type: 'heading', attrs: { level: 2 }, content: [{ type: 'text', text: 'Apple pie' }] },
      {
        type: 'paragraph',
        content: [
          { type: 'text', text: 'A ' },
          { type: 'text', marks: [{ type: 'bold' }], text: 'flaky' },
          { type: 'text', text: ' crust and ' },
          { type: 'text', marks: [{ type: 'italic' }], text: 'tart' },
          { type: 'text', text: ' apples. ' },
          { type: 'text', marks: [{ type: 'bold' }], text: 'Bake' },
          { type: 'text', text: ' it.' },
        ],
      },
      { type: 'paragraph', content: [{ type: 'text', text: 'Serve it warm.' }] },
    ]);

  await page.keyboard.press('ControlOrMeta+z');
  await expect.poll(async () => JSON.stringify(await given(page))).not.toContain('Serve it warm');
});

test('turns a paragraph into a subheading with Mod+Alt+3 and back with Mod+Alt+0', async ({
  page,
}) => {
  const box = await open(page, '?doc=empty');
  await box.click();
  await page.keyboard.type('Crust');
  await page.keyboard.press('ControlOrMeta+Alt+3');
  await expect
    .poll(() => given(page))
    .toEqual([
      { type: 'heading', attrs: { level: 3 }, content: [{ type: 'text', text: 'Crust' }] },
    ]);
  await page.keyboard.press('ControlOrMeta+Alt+0');
  await expect
    .poll(() => given(page))
    .toEqual([{ type: 'paragraph', content: [{ type: 'text', text: 'Crust' }] }]);
});

test('reaches the toolbar by Alt+F10, moves in it by arrow keys, and comes back by Escape', async ({
  page,
}) => {
  const box = await open(page, '?doc=empty');
  await box.click();
  await page.keyboard.type('Pie');

  await page.keyboard.press('Alt+F10');
  const bar = toolbar(page);
  await expect(bar.getByRole('button', { name: 'Text' })).toBeFocused();
  await page.keyboard.press('ArrowRight');
  await expect(bar.getByRole('button', { name: 'Heading', exact: true })).toBeFocused();
  await page.keyboard.press('Enter');

  // The command is applied, and focus is back in the words, where typing carries on.
  await expect(box).toBeFocused();
  await page.keyboard.type(' crust');
  await expect
    .poll(() => given(page))
    .toEqual([
      { type: 'heading', attrs: { level: 2 }, content: [{ type: 'text', text: 'Pie crust' }] },
    ]);

  await page.keyboard.press('Alt+F10');
  await expect(bar.getByRole('button', { name: 'Heading', exact: true })).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(box).toBeFocused();

  // One tab stop: Tab from the toolbar leaves it for the Insert menu, and the next Tab for the text box.
  await page.keyboard.press('Alt+F10');
  await page.keyboard.press('Tab');
  await expect(page.getByRole('button', { name: 'Insert' })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(box).toBeFocused();
});

test('adds a link to the selected words through its dialog, by keyboard', async ({ page }) => {
  const box = await open(page, '?doc=empty');
  await box.click();
  await page.keyboard.type('See my notes');
  for (let i = 0; i < 'notes'.length; i++) {
    await page.keyboard.press('Shift+ArrowLeft');
  }
  await page.keyboard.press('ControlOrMeta+k');

  const dialog = page.getByRole('dialog', { name: 'Add a link' });
  await expect(dialog).toBeVisible();
  const address = dialog.getByRole('textbox', { name: 'Link to' });
  await expect(address).toBeFocused();
  await address.fill('javascript:alert(1)');
  await page.keyboard.press('Enter');
  await expect(dialog.getByText('A link can go to a web address')).toBeVisible();

  await address.fill('example.com/apple pie');
  await page.keyboard.press('Enter');
  await expect(dialog).toBeHidden();
  await expect(box).toBeFocused();

  await expect
    .poll(() => given(page))
    .toEqual([
      {
        type: 'paragraph',
        content: [
          { type: 'text', text: 'See my ' },
          {
            type: 'text',
            marks: [{ type: 'link', attrs: { href: 'https://example.com/apple%20pie' } }],
            text: 'notes',
          },
        ],
      },
    ]);
  await expect(toolbar(page).getByRole('button', { name: 'Link' })).toHaveAttribute(
    'aria-pressed',
    'true',
  );
});

test('shows a post it cannot hold, read-only, and never reports a change', async ({ page }) => {
  const box = await open(page, '?doc=unreadable');
  await expect(page.getByText("This post can't be changed here yet")).toBeVisible();
  await expect(box).toHaveAttribute('contenteditable', 'false');
  await expect(box).toHaveAttribute('aria-readonly', 'true');
  await expect(box).toContainText('Kept');

  await box.focus();
  await page.keyboard.type('more');
  await expect(page.getByTestId('document')).toHaveText('"No change yet"');
  for (const button of await toolbar(page).getByRole('button').all()) {
    await expect(button).toBeDisabled();
  }
});

test('keeps a read-only post readable and focusable', async ({ page }) => {
  const box = await open(page, '?doc=every&readonly');
  await expect(box).toHaveAttribute('aria-readonly', 'true');
  await box.focus();
  await expect(box).toBeFocused();
  await page.keyboard.type('x');
  await expect(page.getByTestId('document')).toHaveText('"No change yet"');
});

test('draws with no inline style and no style element of its own', async ({ page }) => {
  const box = await open(page, '?doc=every');
  expect(await box.locator('[style]').count()).toBe(0);
  expect(await page.locator('style[data-tiptap-style]').count()).toBe(0);
});

test('adds a photo by keyboard alone, with its words, and changes it with Enter (PP5.8)', async ({
  page,
}) => {
  const box = await open(page, '?doc=empty');
  await box.click();
  await page.getByRole('button', { name: 'Insert' }).click();
  await page.getByRole('button', { name: 'Photo', exact: true }).click();

  const dialog = page.getByRole('dialog', { name: 'Add a photo' });
  await expect(dialog).toBeVisible();
  await dialog.getByRole('radio', { name: 'Sliced apples' }).check();
  await dialog.getByLabel('Description of Sliced apples').fill('Apples, peeled and sliced');
  await dialog.getByRole('button', { name: 'Add photo' }).click();
  await expect(dialog).toBeHidden();
  await expect(box).toBeFocused();

  await expect
    .poll(() => given(page))
    .toEqual([
      {
        type: 'image',
        attrs: {
          mediaId: '0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e',
          alt: 'Apples, peeled and sliced',
        },
      },
      { type: 'paragraph' },
    ]);
  await expect(box.locator('[data-block="image"]')).toContainText('Apples, peeled and sliced');

  // The new photo is selected: Enter opens it again.
  await page.keyboard.press('Enter');
  await expect(page.getByRole('dialog', { name: 'Edit photo' })).toBeVisible();
  expect(await violations(page)).toEqual([]);
  await page.keyboard.press('Escape');
  await expect(box).toBeFocused();
});

test('puts a gallery in order with Move up, never by dragging (PP5.8)', async ({ page }) => {
  const box = await open(page, '?doc=empty');
  await box.click();
  await page.getByRole('button', { name: 'Insert' }).click();
  await page.getByRole('button', { name: 'Gallery', exact: true }).click();

  const dialog = page.getByRole('dialog', { name: 'Add a gallery' });
  await dialog.getByRole('checkbox', { name: 'Apple pie on a rack' }).check();
  await dialog.getByRole('checkbox', { name: 'Lattice crust' }).check();
  await dialog.getByRole('button', { name: 'Move Lattice crust up' }).click();
  // Focus stays with the photo that moved: now first, so on its Move down.
  await expect(dialog.getByRole('button', { name: 'Move Lattice crust down' })).toBeFocused();
  await dialog.getByRole('button', { name: 'Add gallery' }).click();

  await expect
    .poll(async () => (await given(page))[0])
    .toEqual({
      type: 'gallery',
      attrs: {
        images: [
          { mediaId: 'a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d', alt: '' },
          { mediaId: '3f2b8c1e-5d4a-4e6f-9a7b-1c2d3e4f5a6b', alt: '' },
        ],
      },
    });
});

test('makes lists, a quote, and a divider from Markdown, and nests a list item by Tab (PP5.9)', async ({
  page,
}) => {
  const box = await open(page, '?doc=empty');
  await box.click();
  await page.keyboard.type('- Apples');
  await page.keyboard.press('Enter');
  await page.keyboard.type('Spices');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Enter');
  await page.keyboard.press('Enter');
  await page.keyboard.press('Enter');
  await page.keyboard.type('> Best pie ever.');
  await page.keyboard.press('Enter');
  await page.keyboard.press('Enter');
  await page.keyboard.type('---');

  await expect
    .poll(async () => (await given(page)).map((block) => block.type))
    .toEqual(['bulletList', 'blockquote', 'horizontalRule', 'paragraph']);
  const list = (await given(page))[0];
  expect(JSON.stringify(list)).toContain(
    '"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"Apples"}]},{"type":"bulletList"',
  );
  await expect(toolbar(page).getByRole('button', { name: 'Bulleted list' })).toBeVisible();
});

test('adds a tip box and a video from the Insert menu (PP5.9)', async ({ page }) => {
  const box = await open(page, '?doc=empty');
  await box.click();
  await page.keyboard.type('Chill the dough.');
  await page.getByRole('button', { name: 'Insert' }).click();
  await page.getByRole('button', { name: 'Tip box', exact: true }).click();
  await expect(box.locator('[data-callout="tip"]')).toContainText('Chill the dough.');

  await page.getByRole('button', { name: 'Insert' }).click();
  await page.getByRole('button', { name: 'Video', exact: true }).click();
  const dialog = page.getByRole('dialog', { name: 'Add a video' });
  await dialog.getByLabel('Video address').fill('https://www.dailymotion.com/video/x1');
  await page.keyboard.press('Enter');
  await expect(dialog.getByText('YouTube and Vimeo')).toBeVisible();
  await dialog.getByLabel('Video address').fill('https://youtu.be/dQw4w9WgXcQ');
  await page.keyboard.press('Enter');
  await expect(dialog).toBeHidden();

  await expect
    .poll(async () => (await given(page)).map((block) => block.type))
    .toEqual(['callout', 'video', 'paragraph']);
});
