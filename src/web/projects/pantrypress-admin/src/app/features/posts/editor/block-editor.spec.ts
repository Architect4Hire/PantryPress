import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import axe from 'axe-core';
import type { BlockDocument } from '../../../core/posts/block-document';
import { EVERY_BLOCK } from '../../../core/posts/block-document.examples';
import { BLOCK_EDITOR_LOADER, BlockEditor } from './block-editor';
import { buildBlockEditor } from './block-editor-engine';
import type { CreateBlockEditor } from './block-editor-handle';

type Editor = ReturnType<typeof buildBlockEditor>['editor'];

@Component({
  imports: [BlockEditor],
  template: `<ppa-block-editor
    label="Post"
    [document]="document()"
    [readonly]="readonly()"
    (documentChange)="changes.push($event)"
  />`,
})
class Host {
  readonly document = signal<BlockDocument | null>(null);
  readonly readonly = signal(false);
  readonly changes: BlockDocument[] = [];
}

function doc(...content: unknown[]): BlockDocument {
  return { version: 1, doc: { type: 'doc', content } } as unknown as BlockDocument;
}

const PIE = doc({ type: 'paragraph', content: [{ type: 'text', text: 'Apple pie' }] });

/** jsdom has no `showModal()`: opened and closed as a browser does, for these specs only. */
function installDialogStandIn(): () => void {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const had = { showModal: proto['showModal'], close: proto['close'] };
  proto['showModal'] = function (this: HTMLDialogElement) {
    this.setAttribute('open', '');
  };
  proto['close'] = function (this: HTMLDialogElement) {
    if (this.hasAttribute('open')) {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    }
  };
  return () => {
    proto['showModal'] = had.showModal;
    proto['close'] = had.close;
  };
}

interface Mounted {
  readonly fixture: ComponentFixture<Host>;
  readonly host: Host;
  readonly root: HTMLElement;
  /** The editor the real engine made, so a spec can place the selection. */
  editor(): Editor;
  surface(): HTMLElement;
  button(name: string): HTMLButtonElement;
  settle(): Promise<void>;
}

/** jsdom measures nothing; ProseMirror asks for a range's boxes when it scrolls the selection into view. */
function installMeasuringStandIn(): () => void {
  const proto = Range.prototype as unknown as Record<string, unknown>;
  const had = { rects: proto['getClientRects'], box: proto['getBoundingClientRect'] };
  proto['getClientRects'] = () => [] as unknown as DOMRectList;
  proto['getBoundingClientRect'] = () => new DOMRect();
  return () => {
    proto['getClientRects'] = had.rects;
    proto['getBoundingClientRect'] = had.box;
  };
}

let restore: (() => void)[] = [];

beforeEach(() => {
  restore = [installDialogStandIn(), installMeasuringStandIn()];
});

afterEach(() => {
  restore.forEach((undo) => undo());
});

async function mount(
  options: {
    document?: BlockDocument | null;
    readonly?: boolean;
    loader?: () => Promise<CreateBlockEditor>;
  } = {},
): Promise<Mounted> {
  let made: Editor | null = null;
  const real: CreateBlockEditor = (editorOptions) => {
    const built = buildBlockEditor(editorOptions);
    made = built.editor;
    return built.handle;
  };
  TestBed.configureTestingModule({
    providers: [
      { provide: BLOCK_EDITOR_LOADER, useValue: options.loader ?? (() => Promise.resolve(real)) },
    ],
  });
  const fixture = TestBed.createComponent(Host);
  const host = fixture.componentInstance;
  host.document.set(options.document === undefined ? PIE : options.document);
  host.readonly.set(options.readonly ?? false);
  const root = fixture.nativeElement as HTMLElement;
  window.document.body.append(root);
  const settle = async () => {
    await fixture.whenStable();
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();
  };
  await settle();
  return {
    fixture,
    host,
    root,
    editor: () => {
      if (!made) {
        throw new Error('The editor has not opened.');
      }
      return made;
    },
    surface: () => root.querySelector<HTMLElement>('[role="textbox"]')!,
    button: (name) => {
      const found = [...root.querySelectorAll<HTMLButtonElement>('[role="toolbar"] button')].find(
        (button) => (button.getAttribute('aria-label') ?? button.textContent?.trim()) === name,
      );
      if (!found) {
        throw new Error(`No ${name} button.`);
      }
      return found;
    },
    settle,
  };
}

function dialog(root: HTMLElement): HTMLDialogElement {
  return root.querySelector('dialog')!;
}

async function axeViolations(context: Element): Promise<string[]> {
  const results = await axe.run(context, {
    runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
    rules: { 'color-contrast': { enabled: false } },
  });
  return results.violations.map(
    (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
  );
}

describe('the block editor (PP5.7)', () => {
  it('says it is opening while its code loads, then shows the toolbar and the text box', async () => {
    let arrive: (create: CreateBlockEditor) => void = () => undefined;
    const pending = new Promise<CreateBlockEditor>((resolve) => (arrive = resolve));
    const { root, surface, settle } = await mount({ loader: () => pending });

    expect(root.querySelector('.ppa-block-editor > pp-progress')?.textContent).toContain(
      'Opening the editor',
    );
    expect(root.querySelector<HTMLElement>('ppa-block-editor-toolbar')?.hidden).toBe(true);

    arrive((options) => buildBlockEditor(options).handle);
    await settle();

    expect(root.querySelector('.ppa-block-editor > pp-progress')).toBeNull();
    expect(root.querySelector<HTMLElement>('ppa-block-editor-toolbar')?.hidden).toBe(false);
    expect(surface().textContent).toBe('Apple pie');
  });

  it('says when it could not open, and opens on Try again', async () => {
    let attempts = 0;
    const { root, surface, settle } = await mount({
      loader: () => {
        attempts++;
        return attempts === 1
          ? Promise.reject(new Error('offline'))
          : Promise.resolve((options) => buildBlockEditor(options).handle);
      },
    });

    expect(root.textContent).toContain("The editor couldn't open");
    expect(await axeViolations(root)).toEqual([]);
    const retry = [...root.querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === 'Try again',
    )!;
    retry.click();
    await settle();

    expect(attempts).toBe(2);
    expect(root.textContent).not.toContain("The editor couldn't open");
    expect(surface().textContent).toBe('Apple pie');
  });

  it('is a named multi-line text box, described by its keys, that the toolbar controls', async () => {
    const { root, surface } = await mount();
    const box = surface();
    const toolbar = root.querySelector('[role="toolbar"]')!;

    expect(box.getAttribute('aria-multiline')).toBe('true');
    expect(window.document.getElementById(box.getAttribute('aria-labelledby')!)?.textContent).toBe(
      'Post',
    );
    expect(box.getAttribute('aria-invalid')).toBe('false');
    expect(box.getAttribute('aria-readonly')).toBe('false');
    expect(box.getAttribute('tabindex')).toBe('0');
    expect(
      window.document.getElementById(box.getAttribute('aria-describedby')!)?.textContent,
    ).toContain('Alt+F10 goes to the formatting buttons');
    expect(toolbar.getAttribute('aria-label')).toBe('Formatting');
    expect(toolbar.getAttribute('aria-controls')).toBe(box.id);
  });

  it('applies a toolbar command to the selection and reports the post', async () => {
    const { host, editor, button, settle } = await mount();
    editor().commands.setTextSelection({ from: 1, to: 6 });
    await settle();
    const bold = button('Bold');
    expect(bold.getAttribute('aria-pressed')).toBe('false');
    expect(bold.getAttribute('aria-keyshortcuts')).toBe('Control+B');

    bold.click();
    await settle();

    expect(bold.getAttribute('aria-pressed')).toBe('true');
    expect(host.changes.at(-1)).toEqual(
      doc({
        type: 'paragraph',
        content: [
          { type: 'text', marks: [{ type: 'bold' }], text: 'Apple' },
          { type: 'text', text: ' pie' },
        ],
      }),
    );
  });

  it('marks the text style the selection is in, and offers no marks in a heading', async () => {
    const { editor, button, settle } = await mount();
    editor().commands.setTextSelection(2);
    await settle();
    expect(button('Text').getAttribute('aria-pressed')).toBe('true');

    button('Heading').click();
    await settle();

    expect(button('Heading').getAttribute('aria-pressed')).toBe('true');
    expect(button('Text').getAttribute('aria-pressed')).toBe('false');
    expect(button('Bold').disabled).toBe(true);
    expect(button('Italic').disabled).toBe(true);
    expect(button('Link').disabled).toBe(true);
  });

  it('keeps a read-only post readable and offers nothing to change it', async () => {
    const { host, root, surface, fixture, settle } = await mount({ readonly: true });

    expect(surface().getAttribute('aria-readonly')).toBe('true');
    expect(surface().getAttribute('contenteditable')).toBe('false');
    expect(surface().textContent).toBe('Apple pie');
    expect(
      [...root.querySelectorAll<HTMLButtonElement>('[role="toolbar"] button')].every(
        (b) => b.disabled,
      ),
    ).toBe(true);

    host.readonly.set(false);
    fixture.detectChanges();
    await settle();
    expect(surface().getAttribute('aria-readonly')).toBe('false');
    expect(surface().getAttribute('contenteditable')).toBe('true');
  });

  it('shows a post it cannot hold read-only, says why, and never reports a change', async () => {
    const { host, root, surface, fixture, settle } = await mount({
      document: doc(
        { type: 'table' },
        { type: 'paragraph', content: [{ type: 'text', text: 'Kept' }] },
      ),
    });

    expect(root.textContent).toContain("This post can't be changed here yet");
    expect(surface().getAttribute('aria-readonly')).toBe('true');
    expect(surface().textContent).toContain('Kept');

    host.readonly.set(false);
    fixture.detectChanges();
    await settle();
    expect(surface().getAttribute('contenteditable')).toBe('false');
    expect(host.changes).toEqual([]);
  });

  it('shows a different post when the screen gives one, and not its own changes again', async () => {
    const { host, fixture, surface, editor, settle } = await mount();
    const first = editor();

    host.document.set(host.document());
    fixture.detectChanges();
    await settle();
    expect(editor()).toBe(first);

    host.document.set(doc({ type: 'paragraph', content: [{ type: 'text', text: 'Plum tart' }] }));
    fixture.detectChanges();
    await settle();
    expect(surface().textContent).toBe('Plum tart');
    expect(editor()).not.toBe(first);
  });

  it('starts an empty post with a placeholder', async () => {
    const { surface } = await mount({ document: null });

    expect(surface().querySelector('p')?.getAttribute('data-placeholder')).toBe('Start writing…');
  });

  describe('links', () => {
    it('adds a link to the selection through the dialog, refusing an address it cannot use', async () => {
      const { host, root, editor, button, settle } = await mount();
      editor().commands.setTextSelection({ from: 1, to: 6 });
      await settle();

      button('Link').click();
      await settle();
      const open = dialog(root);
      expect(open.hasAttribute('open')).toBe(true);
      expect(open.textContent).toContain('Add a link');
      const box = open.querySelector('input')!;

      box.value = 'javascript:alert(1)';
      box.dispatchEvent(new Event('input'));
      open.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
      await settle();
      expect(open.textContent).toContain('A link can go to a web address');
      expect(open.hasAttribute('open')).toBe(true);

      box.value = 'example.com/pies';
      box.dispatchEvent(new Event('input'));
      open.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
      await settle();

      expect(open.hasAttribute('open')).toBe(false);
      expect(host.changes.at(-1)).toEqual(
        doc({
          type: 'paragraph',
          content: [
            {
              type: 'text',
              marks: [{ type: 'link', attrs: { href: 'https://example.com/pies' } }],
              text: 'Apple',
            },
            { type: 'text', text: ' pie' },
          ],
        }),
      );
    });

    it('opens on Mod+K to change or remove the link at the cursor', async () => {
      const { host, root, editor, settle } = await mount({
        document: doc({
          type: 'paragraph',
          content: [
            {
              type: 'text',
              marks: [{ type: 'link', attrs: { href: 'mailto:baker@example.com' } }],
              text: 'Ask',
            },
          ],
        }),
      });
      editor().commands.setTextSelection(2);
      editor().commands.keyboardShortcut('Mod-k');
      await settle();

      const open = dialog(root);
      expect(open.textContent).toContain('Change link');
      expect(open.querySelector('input')!.value).toBe('baker@example.com');

      const remove = [...open.querySelectorAll('button')].find(
        (b) => b.textContent?.trim() === 'Remove link',
      )!;
      remove.click();
      await settle();

      expect(host.changes.at(-1)).toEqual(
        doc({ type: 'paragraph', content: [{ type: 'text', text: 'Ask' }] }),
      );
    });
  });

  it('goes to the toolbar on Alt+F10 and back to the words on Escape', async () => {
    const { root, editor, surface, settle } = await mount();
    editor().commands.focus();
    editor().commands.keyboardShortcut('Alt-F10');
    await settle();

    const focused = window.document.activeElement as HTMLElement;
    expect(focused.closest('[role="toolbar"]')).not.toBeNull();
    expect(focused.tabIndex).toBe(0);

    focused.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    await settle();
    expect(window.document.activeElement).toBe(surface());
    expect(root.contains(window.document.activeElement)).toBe(true);
  });

  it('passes axe with every block in it (contrast is the browser run’s)', async () => {
    const { root } = await mount({ document: EVERY_BLOCK as unknown as BlockDocument });

    expect(await axeViolations(root)).toEqual([]);
  });

  it('is safe to leave before its code arrives', async () => {
    let arrive: (create: CreateBlockEditor) => void = () => undefined;
    const { fixture } = await mount({ loader: () => new Promise((resolve) => (arrive = resolve)) });

    fixture.destroy();
    arrive((options) => buildBlockEditor(options).handle);
    await new Promise((resolve) => setTimeout(resolve));
  });
});
