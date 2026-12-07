import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import axe from 'axe-core';
import { MEDIA_LIBRARY, type MediaItem } from '../../../core/media/media-library';
import type { BlockDocument } from '../../../core/posts/block-document';
import { RecipesClient } from '../../../core/recipes/recipes-client';
import { BLOCK_EDITOR_LOADER, BlockEditor } from './block-editor';
import { buildBlockEditor } from './block-editor-engine';
import type { CreateBlockEditor } from './block-editor-handle';
import { TOO_FEW } from './photo-dialog';

type Editor = ReturnType<typeof buildBlockEditor>['editor'];

const PHOTOS: readonly MediaItem[] = [
  { id: 'p1', name: 'Pie on a rack', width: 1600, height: 1067 },
  { id: 'p2', name: 'Sliced apples', width: 1200, height: 1200 },
  { id: 'p3', name: 'Lattice', width: 1000, height: 1500 },
];

@Component({
  imports: [BlockEditor],
  template: `<ppa-block-editor
    label="Post"
    siteSlug="apple-pie"
    [document]="document()"
    (documentChange)="changes.push($event)"
  />`,
})
class Host {
  readonly document = signal<BlockDocument | null>(null);
  readonly changes: BlockDocument[] = [];
}

class FakeRecipes {
  readonly made: string[] = [];
  readonly asked: string[] = [];
  list = () =>
    Promise.resolve({
      ok: true as const,
      status: 200,
      value: {
        items: [
          {
            id: 'r1',
            title: 'Apple pie',
            updatedAt: '2026-11-26T12:00:00Z',
            archivedAt: null,
            canEdit: true,
          },
          {
            id: 'r2',
            title: 'Plum tart',
            updatedAt: '2026-11-26T12:00:00Z',
            archivedAt: null,
            canEdit: true,
          },
        ],
        nextCursor: null,
      },
    });
  create = (_slug: string, content: { title: string }) => {
    this.made.push(content.title);
    return Promise.resolve({
      ok: true as const,
      status: 201,
      value: { id: 'r-new', title: content.title },
    });
  };
  get = (_slug: string, id: string) => {
    this.asked.push(id);
    return Promise.resolve(
      id === 'r1'
        ? { ok: true as const, status: 200, value: { id, title: 'Apple pie', archivedAt: null } }
        : {
            ok: false as const,
            problem: { status: 404, code: 'recipe-not-found', title: 'Not found.' },
          },
    );
  };
}

function doc(...content: unknown[]): BlockDocument {
  return { version: 1, doc: { type: 'doc', content } } as unknown as BlockDocument;
}

let restore: (() => void)[] = [];

beforeEach(() => {
  const dialog = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const range = Range.prototype as unknown as Record<string, unknown>;
  const had = {
    showModal: dialog['showModal'],
    close: dialog['close'],
    rects: range['getClientRects'],
    box: range['getBoundingClientRect'],
  };
  dialog['showModal'] = function (this: HTMLDialogElement) {
    this.setAttribute('open', '');
  };
  dialog['close'] = function (this: HTMLDialogElement) {
    if (this.hasAttribute('open')) {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    }
  };
  range['getClientRects'] = () => [] as unknown as DOMRectList;
  range['getBoundingClientRect'] = () => new DOMRect();
  restore = [
    () => {
      dialog['showModal'] = had.showModal;
      dialog['close'] = had.close;
      range['getClientRects'] = had.rects;
      range['getBoundingClientRect'] = had.box;
    },
  ];
});

afterEach(() => restore.forEach((undo) => undo()));

async function mount(
  options: {
    document?: BlockDocument | null;
    photos?: readonly MediaItem[];
    /** Pages the library answers in turn, by the cursor asked with; `photos` is one page when not given. */
    pages?: Readonly<Record<string, { items: readonly MediaItem[]; nextCursor: string | null }>>;
  } = {},
) {
  let made: Editor | null = null;
  const real: CreateBlockEditor = (editorOptions) => {
    const built = buildBlockEditor(editorOptions);
    made = built.editor;
    return built.handle;
  };
  const recipes = new FakeRecipes();
  TestBed.configureTestingModule({
    providers: [
      { provide: BLOCK_EDITOR_LOADER, useValue: () => Promise.resolve(real) },
      { provide: RecipesClient, useValue: recipes },
      {
        provide: MEDIA_LIBRARY,
        useValue: {
          list: (_slug: string, cursor?: string | null) =>
            Promise.resolve({
              ok: true,
              status: 200,
              value: options.pages?.[cursor ?? 'first'] ?? {
                items: options.photos ?? PHOTOS,
                nextCursor: null,
              },
            }),
        },
      },
    ],
  });
  const fixture: ComponentFixture<Host> = TestBed.createComponent(Host);
  fixture.componentInstance.document.set(options.document ?? null);
  const root = fixture.nativeElement as HTMLElement;
  window.document.body.append(root);
  const settle = async () => {
    for (let i = 0; i < 3; i++) {
      await fixture.whenStable();
      await new Promise((resolve) => setTimeout(resolve));
    }
  };
  await settle();
  const button = (name: string, within: ParentNode = root) => {
    const found = [...within.querySelectorAll<HTMLButtonElement>('button')].find(
      (b) => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name,
    );
    if (!found) {
      throw new Error(`No ${name} button.`);
    }
    return found;
  };
  const openDialog = () => root.querySelector<HTMLDialogElement>('dialog[open]');
  const insert = async (item: string) => {
    button(item, root.querySelector('pp-dropdown')!).click();
    await settle();
  };
  const last = () => fixture.componentInstance.changes.at(-1)?.doc.content ?? [];
  return { fixture, root, recipes, settle, button, openDialog, insert, last, editor: () => made! };
}

function choose(dialog: HTMLElement, label: string): void {
  const option = [...dialog.querySelectorAll('label')].find((l) => l.textContent?.includes(label));
  const input = option?.querySelector('input') ?? null;
  if (!input) {
    throw new Error(`No ${label} choice.`);
  }
  input.click();
}

function typeInto(field: HTMLInputElement | HTMLTextAreaElement, value: string): void {
  field.value = value;
  field.dispatchEvent(new Event('input'));
}

describe('photo and gallery blocks (PP5.8)', () => {
  it('adds a photo from the library with its words for it', async () => {
    const { insert, openDialog, settle, button, last } = await mount();
    await insert('Photo');
    const dialog = openDialog()!;
    expect(dialog.textContent).toContain('Add a photo');

    choose(dialog, 'Sliced apples');
    await settle();
    typeInto(dialog.querySelector('textarea')!, 'Apples, peeled and sliced');
    button('Add photo', dialog).click();
    await settle();

    expect(openDialog()).toBeNull();
    expect(last()[0]).toEqual({
      type: 'image',
      attrs: { mediaId: 'p2', alt: 'Apples, peeled and sliced' },
    });
  });

  // PP6.9: each photo is shown with its picture, a page at a time, and a photo's own words are offered when it is chosen -
  // never over words already typed.
  it("shows the library's pictures a page at a time and offers a photo's own words", async () => {
    const { insert, openDialog, settle, button, last } = await mount({
      pages: {
        first: {
          items: [{ ...PHOTOS[0], altText: 'A pie cooling', previewUrl: '/api/v1/p1.jpg' }],
          nextCursor: 'page-2',
        },
        'page-2': {
          items: [
            { ...PHOTOS[0], altText: 'A pie cooling', previewUrl: '/api/v1/p1.jpg' },
            { ...PHOTOS[1], altText: null, previewUrl: '/api/v1/p2.jpg' },
          ],
          nextCursor: null,
        },
      },
    });
    await insert('Photo');
    const dialog = openDialog()!;
    expect(
      [...dialog.querySelectorAll('.tiles img')].map((img) => img.getAttribute('src')),
    ).toEqual(['/api/v1/p1.jpg']);
    expect(dialog.querySelector('.tiles img')?.getAttribute('alt')).toBe('');

    button('Show more photos', dialog).click();
    await settle();
    // A photo the list moved onto the next page is shown once.
    expect(dialog.querySelectorAll('.tiles li').length).toBe(2);
    expect(() => button('Show more photos', dialog)).toThrow();

    choose(dialog, 'Pie on a rack');
    await settle();
    expect(dialog.querySelector('textarea')!.value).toBe('A pie cooling');
    typeInto(dialog.querySelector('textarea')!, 'My own words');
    choose(dialog, 'Sliced apples');
    await settle();
    expect(dialog.querySelector('textarea')!.value).toBe('My own words');
    expect(
      await axe
        .run(dialog, { rules: { 'color-contrast': { enabled: false } } })
        .then((r) => r.violations),
    ).toEqual([]);
    button('Add photo', dialog).click();
    await settle();

    expect(last()[0]).toEqual({ type: 'image', attrs: { mediaId: 'p2', alt: 'My own words' } });
  });

  it('says there are no photos ready yet, offers the library, and nothing to add', async () => {
    const { insert, openDialog, button } = await mount({ photos: [] });
    await insert('Photo');
    const dialog = openDialog()!;

    expect(dialog.textContent).toContain('No photos ready yet');
    const library = dialog.querySelector<HTMLAnchorElement>('a[target="_blank"]');
    expect(library?.textContent?.trim()).toBe('Open your photos in a new tab');
    expect(library?.getAttribute('rel')).toBe('noopener');
    expect(() => button('Add photo', dialog)).toThrow();
    expect(
      await axe
        .run(dialog, { rules: { 'color-contrast': { enabled: false } } })
        .then((r) => r.violations),
    ).toEqual([]);
  });

  it('makes a gallery of two or more, in the order chosen and moved, by buttons alone', async () => {
    const { insert, openDialog, settle, button, last } = await mount();
    await insert('Gallery');
    const dialog = openDialog()!;
    choose(dialog, 'Pie on a rack');
    await settle();
    button('Add gallery', dialog).click();
    await settle();
    expect(dialog.textContent).toContain(TOO_FEW);

    choose(dialog, 'Lattice');
    await settle();
    button('Move Lattice up', dialog).click();
    await settle();
    button('Add gallery', dialog).click();
    await settle();

    expect(last()[0]).toEqual({
      type: 'gallery',
      attrs: {
        images: [
          { mediaId: 'p3', alt: '' },
          { mediaId: 'p1', alt: '' },
        ],
      },
    });
  });

  it('changes a selected photo from its button and from Enter, and removes it', async () => {
    const { editor, settle, root, button, openDialog, last } = await mount({
      document: doc({ type: 'image', attrs: { mediaId: 'p1', alt: '' } }, { type: 'paragraph' }),
    });
    editor().commands.setNodeSelection(0);
    await settle();
    button('Edit photo').click();
    await settle();
    const dialog = openDialog()!;
    expect(dialog.textContent).toContain('Edit photo');
    typeInto(dialog.querySelector('textarea')!, 'A golden pie');
    button('Save', dialog).click();
    await settle();
    expect(last()[0]).toEqual({ type: 'image', attrs: { mediaId: 'p1', alt: 'A golden pie' } });

    editor().commands.setNodeSelection(0);
    editor().commands.keyboardShortcut('Enter');
    await settle();
    button('Remove photo', openDialog()!).click();
    await settle();
    expect(last()).toEqual([{ type: 'paragraph' }]);
    expect(root.contains(window.document.activeElement)).toBe(true);
  });
});

describe('video blocks (PP5.9)', () => {
  it('adds a video from its address, refusing a host off the list', async () => {
    const { insert, openDialog, settle, button, last } = await mount();
    await insert('Video');
    const dialog = openDialog()!;
    const box = dialog.querySelector('input')!;

    typeInto(box, 'https://www.dailymotion.com/video/x7tgad0');
    dialog.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await settle();
    expect(dialog.textContent).toContain('YouTube and Vimeo');

    typeInto(box, 'https://youtu.be/dQw4w9WgXcQ');
    button('Add video', dialog).click();
    dialog.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await settle();

    expect(last()[0]).toEqual({
      type: 'video',
      attrs: { provider: 'youtube', videoId: 'dQw4w9WgXcQ' },
    });
  });
});

describe('callouts and dividers from Insert (PP5.9)', () => {
  it('puts the paragraph in a tip box, and adds a divider', async () => {
    const { insert, editor, last, settle } = await mount({
      document: doc({ type: 'paragraph', content: [{ type: 'text', text: 'Chill' }] }),
    });
    editor().commands.setTextSelection(2);
    await settle();
    await insert('Tip box');
    expect(last()[0]).toEqual(expect.objectContaining({ type: 'callout', attrs: { kind: 'tip' } }));

    await insert('Divider');
    expect(last().map((block) => block.type)).toEqual(['callout', 'horizontalRule', 'paragraph']);
  });
});

describe('recipe card blocks (PP5.10)', () => {
  it("adds a card for one of the site's recipes, named by its title", async () => {
    const { insert, openDialog, settle, button, last, root } = await mount();
    await insert('Recipe card');
    const dialog = openDialog()!;
    choose(dialog, 'Plum tart');
    await settle();
    button('Add card', dialog).click();
    await settle();

    expect(last()[0]).toEqual({ type: 'recipeCard', attrs: { recipeId: 'r2' } });
    expect(root.querySelector('[data-block="recipeCard"]')?.textContent).toContain('Plum tart');
  });

  it('makes a new recipe from a title and adds its card', async () => {
    const { insert, openDialog, settle, button, last, recipes } = await mount();
    await insert('Recipe card');
    const dialog = openDialog()!;
    button('Make it and add the card', dialog).click();
    await settle();
    expect(dialog.textContent).toContain('Give the recipe a title.');

    typeInto(dialog.querySelector<HTMLInputElement>('.make input')!, 'Pear crumble');
    button('Make it and add the card', dialog).click();
    await settle();

    expect(recipes.made).toEqual(['Pear crumble']);
    expect(last()[0]).toEqual({ type: 'recipeCard', attrs: { recipeId: 'r-new' } });
  });

  it("reads each card's title once, and says when a recipe is not the blog's", async () => {
    const { root, recipes } = await mount({
      document: doc(
        { type: 'recipeCard', attrs: { recipeId: 'r1' } },
        { type: 'recipeCard', attrs: { recipeId: 'r9' } },
        { type: 'paragraph' },
      ),
    });
    const cards = [...root.querySelectorAll('[data-block="recipeCard"]')].map(
      (card) => card.textContent,
    );

    expect(recipes.asked.sort()).toEqual(['r1', 'r9']);
    expect(cards[0]).toContain('Apple pie');
    expect(cards[1]).toContain("Not one of this blog's recipes");
  });

  it('offers no eleventh card', async () => {
    const cards = Array.from({ length: 10 }, (_, i) => ({
      type: 'recipeCard',
      attrs: { recipeId: `r${i}` },
    }));
    const { root } = await mount({ document: doc(...cards, { type: 'paragraph' }) });
    const item = [...root.querySelectorAll<HTMLButtonElement>('pp-dropdown button')].find((b) =>
      b.textContent?.includes('Recipe card'),
    );

    expect(item?.disabled).toBe(true);
    expect(item?.textContent).toContain('a post holds 10');
  });
});
