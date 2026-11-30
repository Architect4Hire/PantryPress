import { Editor, type JSONContent } from '@tiptap/core';
import type { Node as ProseMirrorNode } from '@tiptap/pm/model';
import { NodeSelection, Selection, type EditorState } from '@tiptap/pm/state';
import { findWrapping } from '@tiptap/pm/transform';
import {
  BLOCK_DOCUMENT_VERSION,
  type BlockDocument,
  type BlockImage,
  type CalloutKind,
  type VideoProvider,
} from '../../../core/posts/block-document';
import type {
  BlockEditorCommand,
  BlockEditorHandle,
  BlockEditorOptions,
  BlockEditorState,
  CreateBlockEditor,
  NewBlock,
  SelectedBlock,
  TextStyle,
  ToolState,
} from './block-editor-handle';
import { COMPACT_TOOLBAR } from './block-editor-handle';
import { postExtensions } from './post-schema';
import { sameJson } from './same-json';

/**
 * The editor itself (PP5.7): TipTap with the post schema, behind `BlockEditorHandle`. The component loads this file
 * when it opens, so it is the one way into TipTap and ProseMirror. It injects no CSS (`injectCSS: false`), so it sets no
 * `<style>` element and no inline style, and checks the document on load (`enableContentCheck`).
 */

const EMPTY_DOC: JSONContent = { type: 'doc', content: [{ type: 'paragraph' }] };
const HEADING_LEVEL: Readonly<Record<Exclude<TextStyle, 'paragraph'>, 2 | 3>> = {
  heading: 2,
  subheading: 3,
};
// Only for asking whether a link could go here; never set.
const PROBE_HREF = 'https://example.com/';

/** The top-level blocks of a document the editor could not read whole, each kept only if it reads alone. */
function readableBlocks(editor: Editor, given: JSONContent): JSONContent {
  const blocks = Array.isArray(given.content) ? given.content : [];
  const kept = blocks.filter((block) => {
    try {
      editor.schema.nodeFromJSON(block).check();
      return (
        editor.schema.topNodeType.contentMatch.matchType(
          editor.schema.nodes[block.type ?? ''] ?? editor.schema.topNodeType,
        ) !== null
      );
    } catch {
      return false;
    }
  });
  return { type: 'doc', content: kept.length > 0 ? kept : [{ type: 'paragraph' }] };
}

/** A block as the document holds it. */
function blockJson(block: NewBlock): JSONContent {
  switch (block.type) {
    case 'image':
      return { type: 'image', attrs: { mediaId: block.image.mediaId, alt: block.image.alt } };
    case 'gallery':
      return {
        type: 'gallery',
        attrs: { images: block.images.map(({ mediaId, alt }) => ({ mediaId, alt })) },
      };
    case 'video':
      return { type: 'video', attrs: { provider: block.provider, videoId: block.videoId } };
    case 'recipeCard':
      return { type: 'recipeCard', attrs: { recipeId: block.recipeId } };
    case 'horizontalRule':
      return { type: 'horizontalRule' };
  }
}

/** The selected node as a block a dialog changes, or null for any other. */
function selectedBlock(node: ProseMirrorNode): SelectedBlock | null {
  const attrs = node.attrs;
  switch (node.type.name) {
    case 'image':
      return {
        type: 'image',
        image: { mediaId: String(attrs['mediaId']), alt: String(attrs['alt']) },
      };
    case 'gallery':
      return { type: 'gallery', images: attrs['images'] as readonly BlockImage[] };
    case 'video':
      return {
        type: 'video',
        provider: attrs['provider'] as VideoProvider,
        videoId: String(attrs['videoId']),
      };
    case 'recipeCard':
      return { type: 'recipeCard', recipeId: String(attrs['recipeId']) };
    default:
      return null;
  }
}

/** The depth of the callout the selection is in, or null. */
function calloutDepth(state: EditorState): number | null {
  const { $from } = state.selection;
  for (let depth = $from.depth; depth > 0; depth--) {
    if ($from.node(depth).type.name === 'callout') {
      return depth;
    }
  }
  return null;
}

/**
 * How far from the window's edges the caret is kept as it moves (ProseMirror's `scrollMargin` and
 * `scrollThreshold`). On a phone's width the formatting row stays at the top of the window while a long post scrolls,
 * one row and a block's button at most, so the top allows for it: the line being written is never under it (2.4.11).
 * Elsewhere the row scrolls away with the page, and ProseMirror's own room is kept.
 */
const CARET_ROOM_COMPACT = { top: 128, bottom: 24, left: 5, right: 5 } as const;
const CARET_ROOM = 5;

/** The editor and its handle. Only the specs reach the editor itself; the component gets the handle alone. */
export function buildBlockEditor(options: BlockEditorOptions): {
  readonly editor: Editor;
  readonly handle: BlockEditorHandle;
} {
  const given: JSONContent = options.document
    ? (options.document.doc as unknown as JSONContent)
    : EMPTY_DOC;
  let contentError = false;
  const compact = options.mount.ownerDocument.defaultView?.matchMedia?.(COMPACT_TOOLBAR).matches;
  const caretRoom = compact ? CARET_ROOM_COMPACT : CARET_ROOM;
  let titles: ReadonlyMap<string, string> = new Map();
  const recipeViews = new Set<() => void>();

  const editor = new Editor({
    element: options.mount,
    extensions: postExtensions({
      placeholder: options.placeholder,
      onLinkRequest: options.onLinkRequest,
      onToolbarRequest: options.onToolbarRequest,
      onBlockSettings: options.onBlockSettings ?? (() => undefined),
      recipeTitle: (id) => titles.get(id) ?? null,
      recipeViews,
    }),
    content: given,
    editable: options.editable,
    injectCSS: false,
    enableContentCheck: true,
    // Read-only text can still be reached by keyboard and read: the surface always has a tab stop.
    coreExtensionOptions: { tabindex: { value: '0' } },
    editorProps: {
      attributes: { ...options.attributes },
      scrollMargin: caretRoom,
      scrollThreshold: caretRoom,
    },
    onContentError: () => {
      contentError = true;
    },
  });

  // The client's check on load (PP5.1): the editor holds the document only if it raised no content error and gives it
  // back exactly as it was given. Anything else - an unknown block, a block out of place, an attribute it has no place
  // for - is shown as well as it can be and never edited, so nothing is quietly rewritten and saved.
  const faithful = !contentError && sameJson(editor.getJSON(), given);
  if (contentError) {
    // TipTap's fallback for a document it cannot read at all is an empty one. Show every top-level block it can read.
    editor.commands.setContent(readableBlocks(editor, given), { emitUpdate: false });
  }
  if (!faithful) {
    editor.setEditable(false, false);
  }

  const read = (): BlockDocument =>
    ({ version: BLOCK_DOCUMENT_VERSION, doc: editor.getJSON() }) as unknown as BlockDocument;

  const tool = (active: boolean, enabled: boolean): ToolState => ({
    active,
    enabled: editor.isEditable && enabled,
  });

  const style = (active: boolean, can: boolean): ToolState => tool(active, active || can);

  /** The whole top-level run of blocks the selection is in, put in a callout of this kind (PP5.9). */
  const wrapInCallout = (kind: CalloutKind, dispatch: boolean): boolean => {
    const now = editor.state;
    const { $from, $to } = now.selection;
    // The range's parent is the document: a callout wraps whole top-level blocks, a list with all its items included.
    const range = $from.blockRange($to, (parent) => parent.type === now.schema.topNodeType);
    const wrapping = range ? findWrapping(range, now.schema.nodes['callout'], { kind }) : null;
    if (!range || !wrapping) {
      return false;
    }
    if (dispatch) {
      editor.view.dispatch(now.tr.wrap(range, wrapping).scrollIntoView());
    }
    return true;
  };

  const toggleCallout = (kind: CalloutKind): boolean => {
    const depth = calloutDepth(editor.state);
    if (depth === null) {
      const done = wrapInCallout(kind, true);
      editor.commands.focus();
      return done;
    }
    const { $from } = editor.state.selection;
    const node = $from.node(depth);
    const position = $from.before(depth);
    const tr = editor.state.tr;
    if (node.attrs['kind'] === kind) {
      // The same kind again takes the words out of the box, whole.
      tr.replaceWith(position, $from.after(depth), node.content);
    } else {
      tr.setNodeMarkup(position, undefined, { kind });
    }
    editor.view.dispatch(tr.scrollIntoView());
    editor.commands.focus();
    return true;
  };

  /** Where a new block goes: after the top-level block the cursor is in, or in place of an empty paragraph. */
  const insert = (block: NewBlock): boolean => {
    const { selection, doc } = editor.state;
    let from: number;
    let to: number;
    if (selection.$from.depth === 0) {
      // A photo or the like is selected, or the cursor sits between blocks: just after it.
      from = to = selection.to;
    } else {
      const { $from } = selection;
      const top = $from.node(1);
      const empty = top.type.name === 'paragraph' && top.content.size === 0;
      from = empty ? $from.before(1) : $from.after(1);
      to = $from.after(1);
    }
    const content: JSONContent[] = [blockJson(block)];
    // A block at the very end gets an empty paragraph after it, so the writing can carry on below.
    const atEnd = to >= doc.content.size;
    if (atEnd) {
      content.push({ type: 'paragraph' });
    }
    const done = editor.chain().focus().insertContentAt({ from, to }, content).run();
    if (!done) {
      return false;
    }
    if (block.type === 'horizontalRule') {
      editor.commands.setTextSelection(Math.min(from + 2, editor.state.doc.content.size));
    } else {
      editor.commands.setNodeSelection(from);
    }
    return true;
  };

  const updateBlock = (block: SelectedBlock): boolean => {
    const { selection } = editor.state;
    if (!(selection instanceof NodeSelection) || selection.node.type.name !== block.type) {
      return false;
    }
    const tr = editor.state.tr.setNodeMarkup(selection.from, undefined, blockJson(block).attrs);
    tr.setSelection(NodeSelection.create(tr.doc, selection.from));
    editor.view.dispatch(tr);
    editor.commands.focus();
    return true;
  };

  const recipeIds = (): string[] => {
    const ids: string[] = [];
    editor.state.doc.forEach((node) => {
      if (node.type.name === 'recipeCard') {
        ids.push(String(node.attrs['recipeId']));
      }
    });
    return ids;
  };

  const state = (): BlockEditorState => {
    const can = editor.can();
    const selection = editor.state.selection;
    const { empty } = selection;
    const depth = calloutDepth(editor.state);
    const callout =
      depth === null ? null : (selection.$from.node(depth).attrs['kind'] as CalloutKind);
    const href = editor.isActive('link')
      ? String(editor.getAttributes('link')['href'] ?? '') || null
      : null;
    return {
      // The style the words are in stays pressable: pressed and disabled at once would read as broken.
      styles: {
        paragraph: style(editor.isActive('paragraph'), can.setParagraph()),
        heading: style(
          editor.isActive('heading', { level: 2 }),
          can.setHeading({ level: HEADING_LEVEL.heading }),
        ),
        subheading: style(
          editor.isActive('heading', { level: 3 }),
          can.setHeading({ level: HEADING_LEVEL.subheading }),
        ),
      },
      bold: tool(editor.isActive('bold'), can.toggleBold()),
      italic: tool(editor.isActive('italic'), can.toggleItalic()),
      link: tool(href !== null, href !== null || can.setMark('link', { href: PROBE_HREF })),
      href,
      hasSelection: !empty,
      bulletList: style(editor.isActive('bulletList'), can.toggleBulletList()),
      orderedList: style(editor.isActive('orderedList'), can.toggleOrderedList()),
      quote: style(editor.isActive('blockquote'), can.toggleBlockquote()),
      callout,
      canCallout: editor.isEditable && (callout !== null || wrapInCallout('tip', false)),
      block: selection instanceof NodeSelection ? selectedBlock(selection.node) : null,
      recipeIds: recipeIds(),
      canInsert: editor.isEditable,
      canUndo: editor.isEditable && can.undo(),
      canRedo: editor.isEditable && can.redo(),
    };
  };

  const setLink = (href: string): boolean => {
    const chain = editor.chain().focus();
    if (editor.isActive('link')) {
      return chain.extendMarkRange('link').setMark('link', { href }).run();
    }
    if (editor.state.selection.empty) {
      // Nothing selected: the address becomes the link's own words.
      const words = href.startsWith('mailto:') ? href.slice('mailto:'.length) : href;
      return chain
        .insertContent({ type: 'text', text: words, marks: [{ type: 'link', attrs: { href } }] })
        .run();
    }
    return chain.setMark('link', { href }).run();
  };

  const run = (command: BlockEditorCommand): boolean => {
    if (!editor.isEditable) {
      return false;
    }
    const chain = editor.chain().focus();
    switch (command.kind) {
      case 'text-style':
        return command.style === 'paragraph'
          ? chain.setParagraph().run()
          : chain.setHeading({ level: HEADING_LEVEL[command.style] }).run();
      case 'bold':
        return chain.toggleBold().run();
      case 'italic':
        return chain.toggleItalic().run();
      case 'set-link':
        return setLink(command.href);
      case 'remove-link':
        return chain.extendMarkRange('link').unsetMark('link').run();
      case 'bullet-list':
        return chain.toggleBulletList().run();
      case 'ordered-list':
        return chain.toggleOrderedList().run();
      case 'quote':
        return chain.toggleBlockquote().run();
      case 'callout':
        return toggleCallout(command.callout);
      case 'insert':
        return insert(command.block);
      case 'update-block':
        return updateBlock(command.block);
      case 'remove-block':
        return editor.state.selection instanceof NodeSelection && chain.deleteSelection().run();
      case 'undo':
        return chain.undo().run();
      case 'redo':
        return chain.redo().run();
    }
  };

  editor.on('update', () => {
    if (faithful) {
      options.onChange(read());
    }
  });
  editor.on('transaction', () => options.onState(state()));

  const handle: BlockEditorHandle = {
    faithful,
    document: read,
    state,
    run,
    setEditable: (editable) => {
      editor.setEditable(faithful && editable, false);
      options.onState(state());
    },
    setAttributes: (attributes) =>
      editor.setOptions({
        editorProps: {
          attributes: { ...attributes },
          scrollMargin: caretRoom,
          scrollThreshold: caretRoom,
        },
      }),
    setRecipeTitles: (next) => {
      titles = next;
      recipeViews.forEach((draw) => draw());
    },
    // At once, not on the next frame as TipTap's command does: a dialog opened next takes this as where focus goes back.
    focus: () => editor.view.focus(),
    goToBlock: (index) => {
      const doc = editor.state.doc;
      if (!Number.isInteger(index) || index < 0 || index >= doc.childCount) {
        return false;
      }
      let pos = 0;
      for (let i = 0; i < index; i++) {
        pos += doc.child(i).nodeSize;
      }
      const node = doc.child(index);
      // A photo, gallery, video, recipe card, or divider is selected whole; text is entered at its start.
      const selection = node.isAtom
        ? NodeSelection.create(doc, pos)
        : Selection.near(doc.resolve(pos + 1));
      editor.view.dispatch(editor.state.tr.setSelection(selection).scrollIntoView());
      editor.view.focus();
      return true;
    },
    destroy: () => editor.destroy(),
  };
  return { editor, handle };
}

export const createBlockEditor: CreateBlockEditor = (options) => buildBlockEditor(options).handle;
