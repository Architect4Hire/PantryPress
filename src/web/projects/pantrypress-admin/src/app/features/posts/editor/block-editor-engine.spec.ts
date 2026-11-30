import { type Editor, getSchema, type JSONContent } from '@tiptap/core';
import { NodeSelection } from '@tiptap/pm/state';
import { BLOCK_TYPES, MARK_TYPES, type BlockDocument } from '../../../core/posts/block-document';
import { EVERY_BLOCK } from '../../../core/posts/block-document.examples';
import type { BlockEditorHandle, BlockEditorOptions } from './block-editor-handle';
import { buildBlockEditor } from './block-editor-engine';
import { sameJson } from './same-json';
import { postExtensions } from './post-schema';

interface Opened {
  readonly editor: Editor;
  readonly handle: BlockEditorHandle;
  readonly changes: BlockDocument[];
  readonly linkRequests: { count: number };
  readonly toolbarRequests: { count: number };
}

const opened: Opened[] = [];

function open(document: BlockDocument | null, editable = true): Opened {
  const mount = window.document.createElement('div');
  window.document.body.append(mount);
  const changes: BlockDocument[] = [];
  const linkRequests = { count: 0 };
  const toolbarRequests = { count: 0 };
  const options: BlockEditorOptions = {
    mount,
    document,
    editable,
    attributes: { 'aria-label': 'Post' },
    placeholder: 'Start writing…',
    onChange: (changed) => changes.push(changed),
    onState: () => undefined,
    onLinkRequest: () => linkRequests.count++,
    onToolbarRequest: () => toolbarRequests.count++,
  };
  const { editor, handle } = buildBlockEditor(options);
  const result = { editor, handle, changes, linkRequests, toolbarRequests };
  opened.push(result);
  return result;
}

/** A document whose `doc.content` is the given blocks, typed loosely so a refusal can be written. */
function doc(...content: unknown[]): BlockDocument {
  return { version: 1, doc: { type: 'doc', content } } as unknown as BlockDocument;
}

function paragraph(text: string, marks?: unknown[]): unknown {
  return { type: 'paragraph', content: [{ type: 'text', ...(marks ? { marks } : {}), text }] };
}

function blocks(editor: Editor): JSONContent[] {
  return editor.getJSON().content ?? [];
}

afterEach(() => {
  for (const { handle } of opened.splice(0)) {
    handle.destroy();
  }
  window.document.body.replaceChildren();
});

describe('the post schema (PP5.7)', () => {
  it('holds exactly the block document node types and marks, marks in canonical order', () => {
    const schema = getSchema(postExtensions());

    expect(Object.keys(schema.nodes).sort()).toEqual([...BLOCK_TYPES].sort());
    expect(Object.keys(schema.marks)).toEqual([...MARK_TYPES]);
  });

  it('gives the attributes the server expects and no others', () => {
    const schema = getSchema(postExtensions());
    const attributes = (name: string) => Object.keys(schema.nodes[name].spec.attrs ?? {}).sort();

    expect(attributes('heading')).toEqual(['level']);
    expect(attributes('orderedList')).toEqual(['start']);
    expect(attributes('bulletList')).toEqual([]);
    expect(attributes('listItem')).toEqual([]);
    expect(attributes('paragraph')).toEqual([]);
    expect(attributes('callout')).toEqual(['kind']);
    expect(attributes('image')).toEqual(['alt', 'mediaId']);
    expect(attributes('gallery')).toEqual(['images']);
    expect(attributes('video')).toEqual(['provider', 'videoId']);
    expect(attributes('recipeCard')).toEqual(['recipeId']);
    expect(Object.keys(schema.marks['link'].spec.attrs ?? {})).toEqual(['href']);
  });
});

describe('loading a post', () => {
  it('gives every block back byte for byte', () => {
    const { handle } = open(EVERY_BLOCK as unknown as BlockDocument);

    expect(handle.faithful).toBe(true);
    expect(JSON.stringify(handle.document())).toBe(JSON.stringify(EVERY_BLOCK));
  });

  it('starts a new post as one empty paragraph', () => {
    const { handle } = open(null);

    expect(handle.faithful).toBe(true);
    expect(handle.document()).toEqual(doc({ type: 'paragraph' }));
  });

  const refused: readonly [string, BlockDocument][] = [
    ['an unknown block', doc({ type: 'table' })],
    ['an unknown mark', doc(paragraph('x', [{ type: 'underline' }]))],
    [
      'a heading at level 1',
      doc({ type: 'heading', attrs: { level: 1 }, content: [{ type: 'text', text: 'x' }] }),
    ],
    [
      'a heading with marks',
      doc({
        type: 'heading',
        attrs: { level: 2 },
        content: [{ type: 'text', marks: [{ type: 'bold' }], text: 'x' }],
      }),
    ],
    [
      'an attribute a paragraph has no place for',
      doc({ type: 'paragraph', attrs: { textAlign: 'center' } }),
    ],
    [
      'an ordered list without its start',
      doc({
        type: 'orderedList',
        content: [{ type: 'listItem', content: [{ type: 'paragraph' }] }],
      }),
    ],
    [
      "TipTap's ordered list type",
      doc({
        type: 'orderedList',
        attrs: { start: 1, type: 'a' },
        content: [{ type: 'listItem', content: [{ type: 'paragraph' }] }],
      }),
    ],
    [
      'a list item that starts with a list',
      doc({
        type: 'bulletList',
        content: [
          {
            type: 'listItem',
            content: [
              {
                type: 'bulletList',
                content: [{ type: 'listItem', content: [{ type: 'paragraph' }] }],
              },
            ],
          },
        ],
      }),
    ],
    [
      'a heading in a quote',
      doc({ type: 'blockquote', content: [{ type: 'heading', attrs: { level: 2 } }] }),
    ],
    [
      'a recipe card in a callout',
      doc({
        type: 'callout',
        attrs: { kind: 'tip' },
        content: [{ type: 'recipeCard', attrs: { recipeId: 'x' } }],
      }),
    ],
    [
      'a callout kind there is none of',
      doc({ type: 'callout', attrs: { kind: 'warning' }, content: [{ type: 'paragraph' }] }),
    ],
    [
      'a video host off the list',
      doc({ type: 'video', attrs: { provider: 'dailymotion', videoId: 'x' } }),
    ],
    ['a photo with no id', doc({ type: 'image', attrs: { alt: '' } })],
    [
      'a gallery that is not a list of photos',
      doc({ type: 'gallery', attrs: { images: [{ mediaId: 'x' }] } }),
    ],
    ['a link with no address', doc(paragraph('x', [{ type: 'link', attrs: {} }]))],
    [
      'a link address that is not words',
      doc(paragraph('x', [{ type: 'link', attrs: { href: 7 } }])),
    ],
  ];

  it.each(refused)('will not edit %s, and never reports a change', (_, given) => {
    const { handle, editor, changes } = open(given);

    expect(handle.faithful).toBe(false);
    expect(editor.isEditable).toBe(false);
    handle.setEditable(true);
    expect(editor.isEditable).toBe(false);
    expect(handle.run({ kind: 'bold' })).toBe(false);
    expect(changes).toEqual([]);
  });

  it('compares documents by value, key order aside', () => {
    expect(sameJson({ a: 1, b: [1, { c: 2 }] }, { b: [1, { c: 2 }], a: 1 })).toBe(true);
    expect(sameJson({ a: 1 }, { a: 1, b: undefined })).toBe(false);
    expect(sameJson([1, 2], [2, 1])).toBe(false);
    expect(sameJson({ a: null }, { a: {} })).toBe(false);
  });
});

describe('pasting', () => {
  function paste(html: string): JSONContent[] {
    const { editor } = open(null);
    // jsdom has no ClipboardEvent; ProseMirror reads nothing from the event but its type.
    editor.view.pasteHTML(html, new Event('paste') as ClipboardEvent);
    return blocks(editor);
  }

  it('keeps only what a post can hold', () => {
    const pasted = paste(
      [
        '<h1>Title</h1>',
        '<p onclick="alert(1)" style="color:red">Hello <u>under</u> <b>bold</b> <i>it</i></p>',
        '<script>alert(1)</script>',
        '<iframe src="https://evil.example/"></iframe>',
        '<img src="https://example.com/pie.jpg" alt="pie">',
        '<table><tr><td>one</td><td>two</td></tr></table>',
        '<div style="columns:2">cols</div>',
      ].join(''),
    );
    const json = JSON.stringify(pasted);

    for (const word of [
      'script',
      'iframe',
      'onclick',
      'style',
      'evil',
      'pie.jpg',
      'underline',
      'table',
    ]) {
      expect(json).not.toContain(word);
    }
    expect(pasted[0]).toEqual({ type: 'paragraph', content: [{ type: 'text', text: 'Title' }] });
    expect(json).toContain('"marks":[{"type":"bold"}],"text":"bold"');
    expect(json).toContain('"marks":[{"type":"italic"}],"text":"it"');
    expect(json).toContain('one');
  });

  it.each([
    'javascript:alert(1)',
    'JaVaScRiPt:alert(1)',
    'data:text/html,<script>alert(1)</script>',
    'https://user@example.com/',
    'ftp://example.com/',
  ])('keeps the words of a link to %s and drops the link', (href) => {
    const pasted = paste(`<p><a href="${href.replaceAll('"', '&quot;')}">words</a></p>`);

    expect(pasted).toEqual([{ type: 'paragraph', content: [{ type: 'text', text: 'words' }] }]);
  });

  it('normalizes a pasted link and keeps nothing but its address', () => {
    const pasted = paste(
      '<p><a href="HTTPS://Example.com/a b" target="_blank" rel="opener" class="x" title="t">pie</a></p>',
    );

    expect(pasted).toEqual([
      {
        type: 'paragraph',
        content: [
          {
            type: 'text',
            marks: [{ type: 'link', attrs: { href: 'https://example.com/a%20b' } }],
            text: 'pie',
          },
        ],
      },
    ]);
  });

  it('keeps headings 2 and 3 as plain words', () => {
    expect(paste('<h2><b>Two</b></h2><h3><a href="https://e.com/">Three</a></h3>')).toEqual([
      { type: 'heading', attrs: { level: 2 }, content: [{ type: 'text', text: 'Two' }] },
      { type: 'heading', attrs: { level: 3 }, content: [{ type: 'text', text: 'Three' }] },
    ]);
  });

  it('reads an ordered list start within the limit', () => {
    const starts = (html: string) =>
      paste(html)
        .filter((block) => block.type === 'orderedList')
        .map((block) => block.attrs?.['start']);

    expect(starts('<ol start="4" type="a"><li>x</li></ol>')).toEqual([4]);
    expect(starts('<ol start="-3"><li>x</li></ol>')).toEqual([1]);
    expect(starts('<ol start="99999"><li>x</li></ol>')).toEqual([9999]);
    expect(starts('<ol start="pie"><li>x</li></ol>')).toEqual([1]);
  });

  it("takes back this editor's own copied blocks, and refuses a foreign video", () => {
    const pasted = paste(
      [
        '<figure data-block="image" data-media-id="m1" data-alt="Pie"></figure>',
        '<figure data-block="video" data-provider="youtube" data-video-id="dQw4w9WgXcQ"></figure>',
        '<figure data-block="video" data-provider="dailymotion" data-video-id="x"></figure>',
        '<figure data-block="gallery" data-images="not json"></figure>',
        '<figure data-block="recipeCard" data-recipe-id="r1"></figure>',
      ].join(''),
    );

    expect(pasted.filter((block) => block.type !== 'paragraph')).toEqual([
      { type: 'image', attrs: { mediaId: 'm1', alt: 'Pie' } },
      { type: 'video', attrs: { provider: 'youtube', videoId: 'dQw4w9WgXcQ' } },
      { type: 'recipeCard', attrs: { recipeId: 'r1' } },
    ]);
  });

  it('writes no inline style and adds no style element', () => {
    const before = window.document.querySelectorAll('style').length;
    const { editor } = open(EVERY_BLOCK as unknown as BlockDocument);

    expect(editor.view.dom.querySelectorAll('[style]')).toHaveLength(0);
    expect(window.document.querySelectorAll('style')).toHaveLength(before);
  });
});

describe('the toolbar commands', () => {
  it('bolds and italicizes a selection, marks in canonical order', () => {
    const { editor, handle, changes } = open(doc(paragraph('Hello world')));
    editor.commands.setTextSelection({ from: 1, to: 6 });

    expect(handle.run({ kind: 'italic' })).toBe(true);
    expect(handle.run({ kind: 'set-link', href: 'https://example.com/' })).toBe(true);
    expect(handle.run({ kind: 'bold' })).toBe(true);

    expect(handle.state().bold.active).toBe(true);
    expect(handle.state().italic.active).toBe(true);
    expect(handle.state().href).toBe('https://example.com/');
    expect(changes.at(-1)).toEqual(
      doc({
        type: 'paragraph',
        content: [
          {
            type: 'text',
            marks: [
              { type: 'link', attrs: { href: 'https://example.com/' } },
              { type: 'bold' },
              { type: 'italic' },
            ],
            text: 'Hello',
          },
          { type: 'text', text: ' world' },
        ],
      }),
    );
  });

  it('turns a paragraph into a heading and drops its marks, and back', () => {
    const { editor, handle } = open(doc(paragraph('Pie', [{ type: 'bold' }])));
    editor.commands.setTextSelection(2);

    expect(handle.run({ kind: 'text-style', style: 'subheading' })).toBe(true);
    expect(blocks(editor)).toEqual([
      { type: 'heading', attrs: { level: 3 }, content: [{ type: 'text', text: 'Pie' }] },
    ]);
    expect(handle.state().styles.subheading).toEqual({ active: true, enabled: true });
    expect(handle.state().bold.enabled).toBe(false);
    expect(handle.state().italic.enabled).toBe(false);
    expect(handle.state().link.enabled).toBe(false);

    expect(handle.run({ kind: 'text-style', style: 'paragraph' })).toBe(true);
    expect(handle.state().styles.paragraph.active).toBe(true);
  });

  it('adds the address itself when nothing is selected, without the mailto', () => {
    const { editor, handle } = open(doc(paragraph('Ask ')));
    editor.commands.setTextSelection(5);

    handle.run({ kind: 'set-link', href: 'mailto:baker@example.com' });

    expect(blocks(editor)).toEqual([
      {
        type: 'paragraph',
        content: [
          { type: 'text', text: 'Ask ' },
          {
            type: 'text',
            marks: [{ type: 'link', attrs: { href: 'mailto:baker@example.com' } }],
            text: 'baker@example.com',
          },
        ],
      },
    ]);
  });

  it('changes and removes the whole link the cursor is in', () => {
    const link = (href: string) => [{ type: 'link', attrs: { href } }];
    const { editor, handle } = open(doc(paragraph('my notes', link('https://a.example/'))));
    editor.commands.setTextSelection(3);

    handle.run({ kind: 'set-link', href: 'https://b.example/' });
    expect(blocks(editor)).toEqual([paragraph('my notes', link('https://b.example/'))]);

    editor.commands.setTextSelection(3);
    handle.run({ kind: 'remove-link' });
    expect(blocks(editor)).toEqual([paragraph('my notes')]);
  });

  it('undoes and redoes', () => {
    const { editor, handle } = open(doc(paragraph('Pie')));
    editor.commands.setTextSelection({ from: 1, to: 4 });
    expect(handle.state().canUndo).toBe(false);

    handle.run({ kind: 'bold' });
    expect(handle.state().canUndo).toBe(true);
    handle.run({ kind: 'undo' });
    expect(blocks(editor)).toEqual([paragraph('Pie')]);
    expect(handle.state().canRedo).toBe(true);
    handle.run({ kind: 'redo' });
    expect(blocks(editor)).toEqual([paragraph('Pie', [{ type: 'bold' }])]);
  });

  it('offers nothing while read-only', () => {
    const { editor, handle, changes } = open(doc(paragraph('Pie')), false);
    editor.commands.setTextSelection({ from: 1, to: 4 });
    const state = handle.state();

    expect(
      [state.bold, state.italic, state.link, ...Object.values(state.styles)].some(
        (tool) => tool.enabled,
      ),
    ).toBe(false);
    expect(handle.run({ kind: 'bold' })).toBe(false);
    expect(changes).toEqual([]);
    expect(editor.view.dom.getAttribute('tabindex')).toBe('0');

    handle.setEditable(true);
    expect(handle.state().bold.enabled).toBe(true);
  });

  it('says nothing is a link on a photo', () => {
    const { editor, handle } = open(
      doc({ type: 'image', attrs: { mediaId: 'm', alt: '' } }, paragraph('x')),
    );
    editor.commands.setNodeSelection(0);

    expect(handle.state().link.enabled).toBe(false);
    expect(handle.state().bold.enabled).toBe(false);
  });
});

describe('the keys', () => {
  it('asks for a link on Mod+K only while editable, and for the toolbar on Alt+F10', () => {
    const editable = open(doc(paragraph('x')));
    editable.editor.commands.keyboardShortcut('Mod-k');
    editable.editor.commands.keyboardShortcut('Alt-F10');
    expect(editable.linkRequests.count).toBe(1);
    expect(editable.toolbarRequests.count).toBe(1);

    const readOnly = open(doc(paragraph('x')), false);
    readOnly.editor.commands.keyboardShortcut('Mod-k');
    expect(readOnly.linkRequests.count).toBe(0);
  });

  it('nests a list item on Tab, but never past three deep', () => {
    const item = (text: string, list?: unknown) => ({
      type: 'listItem',
      content: [paragraph(text), ...(list ? [list] : [])],
    });
    const bullets = (...items: unknown[]) => ({ type: 'bulletList', content: items });
    const { editor } = open(
      doc(bullets(item('one', bullets(item('two', bullets(item('three'), item('four'))))))),
    );
    const textPosition = (word: string) => {
      let found = -1;
      editor.state.doc.descendants((node, position) => {
        if (node.isText && node.text === word) {
          found = position + 1;
        }
      });
      return found;
    };

    editor.commands.setTextSelection(textPosition('four'));
    editor.commands.keyboardShortcut('Tab');
    expect(JSON.stringify(blocks(editor))).toBe(
      JSON.stringify([
        bullets(item('one', bullets(item('two', bullets(item('three'), item('four')))))),
      ]),
    );

    editor.commands.setTextSelection(textPosition('four'));
    editor.commands.keyboardShortcut('Shift-Tab');
    editor.commands.setTextSelection(textPosition('four'));
    editor.commands.keyboardShortcut('Tab');
    expect(JSON.stringify(blocks(editor))).toBe(
      JSON.stringify([
        bullets(item('one', bullets(item('two', bullets(item('three'), item('four')))))),
      ]),
    );
  });

  it('makes lists and quotes from their shortcuts and Markdown (PP5.9)', () => {
    const { editor } = open(doc(paragraph('x')));
    editor.commands.setTextSelection(1);
    editor.commands.keyboardShortcut('Mod-Shift-8');
    expect(blocks(editor)[0].type).toBe('bulletList');
    editor.commands.keyboardShortcut('Mod-Shift-7');
    expect(blocks(editor)[0]).toEqual(
      expect.objectContaining({ type: 'orderedList', attrs: { start: 1 } }),
    );
    editor.commands.keyboardShortcut('Mod-Shift-7');
    editor.commands.keyboardShortcut('Mod-Shift-b');
    expect(blocks(editor)[0].type).toBe('blockquote');
  });
});

/** Types text at the cursor as a person does, so Markdown input rules run. */
function type(editor: Editor, text: string): void {
  for (const char of text) {
    const { from, to } = editor.state.selection;
    const handled = editor.view.someProp('handleTextInput', (handle) =>
      handle(editor.view, from, to, char, () => editor.state.tr.insertText(char, from, to)),
    );
    if (!handled) {
      editor.view.dispatch(editor.state.tr.insertText(char, from, to));
    }
  }
}

describe('Markdown for lists, quotes, and dividers (PP5.9)', () => {
  it.each([
    ['- ', 'bulletList', undefined],
    ['1. ', 'orderedList', { start: 1 }],
    ['42. ', 'orderedList', { start: 42 }],
    ['99999. ', 'orderedList', { start: 9999 }],
    ['> ', 'blockquote', undefined],
  ])('%s starts a %s', (typed, kind, attrs) => {
    const { editor } = open(null);
    editor.commands.setTextSelection(1);
    type(editor, typed);

    expect(blocks(editor)[0]).toEqual(
      expect.objectContaining({ type: kind, ...(attrs ? { attrs } : {}) }),
    );
  });

  it('--- makes a divider', () => {
    const { editor } = open(null);
    editor.commands.setTextSelection(1);
    type(editor, '---');

    expect(blocks(editor).map((block) => block.type)).toContain('horizontalRule');
  });
});

describe('adding and changing blocks (PP5.8 to PP5.10)', () => {
  const photo = { mediaId: '3f2b8c1e-5d4a-4e6f-9a7b-1c2d3e4f5a6b', alt: 'Pie' };

  it('puts a new block in place of an empty paragraph, with a paragraph after it at the end', () => {
    const { editor, handle } = open(null);
    editor.commands.setTextSelection(1);

    expect(handle.run({ kind: 'insert', block: { type: 'image', image: photo } })).toBe(true);
    expect(blocks(editor)).toEqual([{ type: 'image', attrs: photo }, { type: 'paragraph' }]);
    expect(handle.state().block).toEqual({ type: 'image', image: photo });
  });

  it('puts a new block after the block the cursor is in, never inside a list or callout', () => {
    const { editor, handle } = open(
      doc(
        { type: 'callout', attrs: { kind: 'tip' }, content: [paragraph('Chill it')] },
        paragraph('After'),
      ),
    );
    editor.commands.setTextSelection(3);
    handle.run({ kind: 'insert', block: { type: 'recipeCard', recipeId: 'r1' } });

    expect(blocks(editor).map((block) => block.type)).toEqual([
      'callout',
      'recipeCard',
      'paragraph',
    ]);
    expect(handle.state().recipeIds).toEqual(['r1']);
  });

  it('adds a divider and carries on writing below it', () => {
    const { editor, handle } = open(doc(paragraph('One')));
    editor.commands.setTextSelection(4);
    handle.run({ kind: 'insert', block: { type: 'horizontalRule' } });
    type(editor, 'Two');

    expect(blocks(editor)).toEqual([
      paragraph('One'),
      { type: 'horizontalRule' },
      paragraph('Two'),
    ]);
  });

  it('changes and removes the selected block, and only one of the same kind', () => {
    const { editor, handle } = open(
      doc(
        { type: 'video', attrs: { provider: 'youtube', videoId: 'dQw4w9WgXcQ' } },
        paragraph('x'),
      ),
    );
    editor.commands.setNodeSelection(0);

    expect(handle.run({ kind: 'update-block', block: { type: 'image', image: photo } })).toBe(
      false,
    );
    expect(
      handle.run({
        kind: 'update-block',
        block: { type: 'video', provider: 'vimeo', videoId: '76979871' },
      }),
    ).toBe(true);
    expect(blocks(editor)[0]).toEqual({
      type: 'video',
      attrs: { provider: 'vimeo', videoId: '76979871' },
    });
    expect(handle.state().block).toEqual({ type: 'video', provider: 'vimeo', videoId: '76979871' });

    expect(handle.run({ kind: 'remove-block' })).toBe(true);
    expect(blocks(editor)).toEqual([paragraph('x')]);
  });

  it('keeps a gallery as its photos, in order', () => {
    const { editor, handle } = open(null);
    editor.commands.setTextSelection(1);
    const images = [photo, { mediaId: 'b', alt: '' }];
    handle.run({ kind: 'insert', block: { type: 'gallery', images } });

    expect(blocks(editor)[0]).toEqual({ type: 'gallery', attrs: { images } });
  });

  it("opens a selected block's settings on Enter, and only a block that has them", () => {
    const { editor, handle } = open(
      doc({ type: 'recipeCard', attrs: { recipeId: 'r1' } }, paragraph('x')),
    );
    let asked = 0;
    const opened = buildBlockEditor({
      mount: window.document.body.appendChild(window.document.createElement('div')),
      document: doc(
        { type: 'recipeCard', attrs: { recipeId: 'r1' } },
        { type: 'horizontalRule' },
        paragraph('x'),
      ),
      editable: true,
      attributes: {},
      placeholder: '',
      onChange: () => undefined,
      onState: () => undefined,
      onLinkRequest: () => undefined,
      onToolbarRequest: () => undefined,
      onBlockSettings: () => asked++,
    });
    opened.editor.commands.setNodeSelection(0);
    opened.editor.commands.keyboardShortcut('Enter');
    opened.editor.commands.setNodeSelection(1);
    opened.editor.commands.keyboardShortcut('Enter');
    opened.handle.destroy();

    expect(asked).toBe(1);
    expect(handle.state().recipeIds).toEqual(['r1']);
    expect(editor).toBeDefined();
  });

  it('names a recipe card by its title once given, and only in the editor', () => {
    const { editor, handle } = open(
      doc({ type: 'recipeCard', attrs: { recipeId: 'r1' } }, paragraph('x')),
    );
    const card = () => editor.view.dom.querySelector('[data-block="recipeCard"]')!;
    expect(card().textContent).toContain('From your recipes');

    handle.setRecipeTitles(new Map([['r1', 'Apple pie']]));
    expect(card().textContent).toContain('Apple pie');
    expect(handle.document()).toEqual(
      doc({ type: 'recipeCard', attrs: { recipeId: 'r1' } }, paragraph('x')),
    );
  });
});

describe('callouts (PP5.9)', () => {
  it('puts the blocks the cursor is in in a box, changes its kind, and takes them out whole', () => {
    const { editor, handle } = open(doc(paragraph('Chill'), paragraph('Twice')));
    editor.commands.setTextSelection({ from: 2, to: 10 });

    expect(handle.state().canCallout).toBe(true);
    handle.run({ kind: 'callout', callout: 'tip' });
    expect(blocks(editor)).toEqual([
      {
        type: 'callout',
        attrs: { kind: 'tip' },
        content: [paragraph('Chill'), paragraph('Twice')],
      },
    ]);
    expect(handle.state().callout).toBe('tip');

    handle.run({ kind: 'callout', callout: 'note' });
    expect(blocks(editor)[0].attrs).toEqual({ kind: 'note' });

    editor.commands.setTextSelection(3);
    handle.run({ kind: 'callout', callout: 'note' });
    expect(blocks(editor)).toEqual([paragraph('Chill'), paragraph('Twice')]);
  });

  it('boxes a whole list from inside it, and never a heading', () => {
    const list = {
      type: 'bulletList',
      content: [
        { type: 'listItem', content: [paragraph('a')] },
        { type: 'listItem', content: [paragraph('b')] },
      ],
    };
    const { editor, handle } = open(
      doc(list, { type: 'heading', attrs: { level: 2 }, content: [{ type: 'text', text: 'H' }] }),
    );
    editor.commands.setTextSelection(4);
    handle.run({ kind: 'callout', callout: 'tip' });
    expect(blocks(editor)[0]).toEqual({ type: 'callout', attrs: { kind: 'tip' }, content: [list] });

    const heading = editor.state.doc.content.size - 2;
    editor.commands.setTextSelection(heading);
    expect(handle.state().canCallout).toBe(false);
  });
});

describe('pasting a video (PP5.9)', () => {
  it('reads an allow-listed embed as its host and id, and drops any other iframe', () => {
    const { editor } = open(null);
    editor.view.pasteHTML(
      '<iframe src="https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?start=3"></iframe>' +
        '<iframe src="https://player.vimeo.com/video/76979871"></iframe>' +
        '<iframe src="https://evil.example/embed/x"></iframe>',
      new Event('paste') as ClipboardEvent,
    );

    expect(blocks(editor).filter((block) => block.type !== 'paragraph')).toEqual([
      { type: 'video', attrs: { provider: 'youtube', videoId: 'dQw4w9WgXcQ' } },
      { type: 'video', attrs: { provider: 'vimeo', videoId: '76979871' } },
    ]);
    expect(JSON.stringify(blocks(editor))).not.toContain('evil');
  });
});

describe('going to a block (PP5.18)', () => {
  // jsdom lays nothing out: scrolling text into view asks a range for rectangles it does not have.
  const range = Range.prototype as unknown as Record<string, unknown>;
  const had = { rects: range['getClientRects'], box: range['getBoundingClientRect'] };
  beforeEach(() => {
    range['getClientRects'] = () => [] as unknown as DOMRectList;
    range['getBoundingClientRect'] = () => new DOMRect();
  });
  afterEach(() => {
    range['getClientRects'] = had.rects;
    range['getBoundingClientRect'] = had.box;
  });

  it('selects a photo or card whole, enters text at its start, and refuses a block that is not there', () => {
    const { editor, handle } = open(
      doc(
        paragraph('Preheat the oven.'),
        { type: 'recipeCard', attrs: { recipeId: '7c9e6679-7425-40de-944b-e07fc1f90ae7' } },
        { type: 'bulletList', content: [{ type: 'listItem', content: [paragraph('Apples')] }] },
      ),
    );

    expect(handle.goToBlock(1)).toBe(true);
    expect(editor.state.selection).toBeInstanceOf(NodeSelection);
    expect(editor.state.selection.from).toBe(editor.state.doc.child(0).nodeSize);
    expect(editor.view.hasFocus() || document.activeElement === editor.view.dom).toBe(true);

    expect(handle.goToBlock(2)).toBe(true);
    const at = editor.state.selection.$from;
    expect(editor.state.selection.empty).toBe(true);
    expect(at.parent.textContent).toBe('Apples');
    expect(at.parentOffset).toBe(0);

    expect(handle.goToBlock(3)).toBe(false);
    expect(handle.goToBlock(-1)).toBe(false);
  });
});
