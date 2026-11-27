import {
  type AnyExtension,
  type Editor,
  Extension,
  type KeyboardShortcutCommand,
  Mark,
  Node,
  wrappingInputRule,
} from '@tiptap/core';
import Blockquote from '@tiptap/extension-blockquote';
import Bold from '@tiptap/extension-bold';
import Document from '@tiptap/extension-document';
import Heading from '@tiptap/extension-heading';
import HorizontalRule from '@tiptap/extension-horizontal-rule';
import Italic from '@tiptap/extension-italic';
import { BulletList, ListItem, OrderedList } from '@tiptap/extension-list';
import Paragraph from '@tiptap/extension-paragraph';
import Text from '@tiptap/extension-text';
import { Gapcursor, Placeholder, UndoRedo } from '@tiptap/extensions';
import type { NodeType, Node as ProseMirrorNode } from '@tiptap/pm/model';
import { NodeSelection, Plugin, PluginKey, type Transaction } from '@tiptap/pm/state';
import { sinkListItem } from '@tiptap/pm/schema-list';
import {
  BLOCK_DOCUMENT_LIMITS,
  type BlockImage,
  CALLOUT_KINDS,
  type CalloutKind,
  VIDEO_PROVIDERS,
  type VideoProvider,
} from '../../../core/posts/block-document';
import { readLink } from './block-links';
import { readVideo } from './block-videos';

/**
 * The post's block schema in the editor (POST-001, POST-002; PP5.7): TipTap's single extensions, trimmed to exactly what
 * `BlockDocumentReader` accepts (PP5.2), and our own nodes for what TipTap has no fitting one for. Never StarterKit:
 * every node, mark, attribute, shortcut, and input rule here is chosen. The editor checks each attribute's kind on load
 * (`validate`), so a document it cannot hold is noticed rather than quietly changed; the server stays the authority.
 *
 * Text blocks and marks are typed (PP5.7); lists, quotes, callouts, and dividers come from the toolbar, the Insert menu,
 * their shortcuts, and Markdown (PP5.9). Photos, galleries, videos, and recipe cards are blocks of their own: selected,
 * they are changed in a dialog (Enter or a double click; PP5.8 to PP5.10), and removed like any block.
 */

export interface PostSchemaHooks {
  readonly placeholder: string;
  /** Mod+K. */
  readonly onLinkRequest: () => void;
  /** Alt+F10. */
  readonly onToolbarRequest: () => void;
  /** Enter or a double click on a photo, gallery, video, or recipe card: change it. */
  readonly onBlockSettings: () => void;
  /** A recipe's title, once the screen has it, for its card. */
  readonly recipeTitle: (recipeId: string) => string | null;
  /** Where each recipe card's view registers to be drawn again when titles arrive. */
  readonly recipeViews: Set<() => void>;
}

const NO_HOOKS: PostSchemaHooks = {
  placeholder: '',
  onLinkRequest: () => undefined,
  onToolbarRequest: () => undefined,
  onBlockSettings: () => undefined,
  recipeTitle: () => null,
  recipeViews: new Set(),
};

/** The blocks that are changed in a dialog rather than typed into. */
export const SETTINGS_BLOCKS = ['image', 'gallery', 'video', 'recipeCard'] as const;
export type SettingsBlock = (typeof SETTINGS_BLOCKS)[number];

export function isSettingsBlock(name: string): name is SettingsBlock {
  return (SETTINGS_BLOCKS as readonly string[]).includes(name);
}

const LIST_TYPES = new Set(['bulletList', 'orderedList']);

/** What each labelled block says it is, in the blogger's words. */
export const BLOCK_WORDS = {
  image: 'Photo',
  imageWithoutAlt: 'No description yet',
  gallery: 'Gallery',
  video: 'Video',
  recipeCard: 'Recipe card',
  recipeCardDetail: 'From your recipes',
} as const;

export const CALLOUT_WORDS: Readonly<Record<CalloutKind, string>> = { tip: 'Tip', note: 'Note' };

export const VIDEO_WORDS: Readonly<Record<VideoProvider, string>> = {
  youtube: 'YouTube',
  vimeo: 'Vimeo',
};

function mustBeString(value: unknown): void {
  if (typeof value !== 'string') {
    throw new RangeError('Expected a string.');
  }
}

function mustBeOneOf(list: readonly string[]): (value: unknown) => void {
  return (value) => {
    if (typeof value !== 'string' || !list.includes(value)) {
      throw new RangeError(`Expected one of ${list.join(', ')}.`);
    }
  };
}

function isBlockImage(value: unknown): value is BlockImage {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return false;
  }
  const keys = Object.keys(value);
  const image = value as Record<string, unknown>;
  return (
    keys.length === 2 && typeof image['mediaId'] === 'string' && typeof image['alt'] === 'string'
  );
}

/** A gallery's photos from our own copied HTML, or null when they are not a list of photos. */
function readImages(json: string | null): readonly BlockImage[] | null {
  if (json === null) {
    return null;
  }
  try {
    const value: unknown = JSON.parse(json);
    return Array.isArray(value) && value.length > 0 && value.every(isBlockImage)
      ? value.map(({ mediaId, alt }) => ({ mediaId, alt }))
      : null;
  } catch {
    return null;
  }
}

function readStart(attribute: string | null): number {
  const start = attribute === null ? 1 : Number.parseInt(attribute, 10);
  return Number.isSafeInteger(start) && start >= 1
    ? Math.min(start, BLOCK_DOCUMENT_LIMITS.maxOrderedListStart)
    : 1;
}

/** How deep lists nest anywhere in a document: 0 with none, 1 for a list, 2 for a list inside one. */
export function deepestList(node: ProseMirrorNode, depth = 0): number {
  const here = LIST_TYPES.has(node.type.name) ? depth + 1 : depth;
  let deepest = here;
  node.forEach((child) => {
    deepest = Math.max(deepest, deepestList(child, here));
  });
  return deepest;
}

/** Tab in a list item: nest it under the one above, unless that would take a list past three deep. */
function sinkWithinDepth(editor: Editor, itemType: NodeType): boolean {
  let sunk: Transaction | null = null;
  const sinks = sinkListItem(itemType)(editor.state, (transaction) => {
    sunk = transaction;
  });
  const transaction = sunk as Transaction | null;
  if (
    !sinks ||
    transaction === null ||
    deepestList(transaction.doc) > BLOCK_DOCUMENT_LIMITS.maxListDepth
  ) {
    return false;
  }
  editor.view.dispatch(transaction);
  return true;
}

/** The link mark, our own (PP5.1): `href` and nothing else, never set by typing, and only to an address `readLink` gave. */
export const LinkMark = Mark.create({
  name: 'link',
  // Above bold and italic, so marks are listed link, bold, italic: the canonical order.
  priority: 1000,
  inclusive: false,
  keepOnSplit: false,
  addAttributes() {
    return {
      href: {
        isRequired: true,
        rendered: false,
        validate: mustBeString,
        parseHTML: (element: HTMLElement) => {
          const reading = readLink(element.getAttribute('href') ?? '');
          return reading.ok ? reading.href : null;
        },
      },
    };
  },
  parseHTML() {
    // A pasted link the server would refuse (javascript:, data:, a user name) keeps its words and loses its link.
    return [
      {
        tag: 'a[href]',
        getAttrs: (element) => (readLink(element.getAttribute('href') ?? '').ok ? null : false),
      },
    ];
  },
  renderHTML({ mark }) {
    // In the editor a link is never followed, but its address is still only ever a readable web or email address.
    const reading = readLink(String(mark.attrs['href']));
    return [
      'a',
      { href: reading.ok ? reading.href : null, rel: 'noopener noreferrer nofollow' },
      0,
    ];
  },
});

const PostHeading = Heading.extend({
  // A heading is plain words: its run carries no marks (PP5.2).
  marks: '',
  addAttributes() {
    return {
      level: {
        default: 2,
        rendered: false,
        validate: (value: unknown) => {
          if (value !== 2 && value !== 3) {
            throw new RangeError('Expected heading level 2 or 3.');
          }
        },
      },
    };
  },
}).configure({ levels: [2, 3] });

// Lists keep TipTap's keys (Mod+Shift+8, Mod+Shift+7) and Markdown (`- `, `1. `), PP5.9. A numbered list's start is
// read within the limit, and only `start` is kept: TipTap's `type` is not part of a post (PP5.2).
const PostBulletList = BulletList;

const PostOrderedList = OrderedList.extend({
  addInputRules() {
    return [
      wrappingInputRule({
        find: /^(\d+)\.\s$/,
        type: this.type,
        getAttributes: (match) => ({ start: readStart(match[1] ?? null) }),
        joinPredicate: (match, node) =>
          node.childCount + Number(node.attrs['start']) === readStart(match[1] ?? null),
      }),
    ];
  },
  addAttributes() {
    return {
      start: {
        default: 1,
        validate: (value: unknown) => {
          if (!Number.isSafeInteger(value)) {
            throw new RangeError('Expected a whole number.');
          }
        },
        parseHTML: (element: HTMLElement) => readStart(element.getAttribute('start')),
        renderHTML: (attributes: Record<string, unknown>) =>
          attributes['start'] === 1 ? {} : { start: attributes['start'] },
      },
    };
  },
});

const PostListItem = ListItem.extend({
  // A paragraph, then at most one nested list (PP5.2).
  content: 'paragraph (bulletList | orderedList)?',
  addKeyboardShortcuts() {
    return {
      Enter: () => this.editor.commands.splitListItem(this.name),
      Tab: () => sinkWithinDepth(this.editor, this.type),
      'Shift-Tab': () => this.editor.commands.liftListItem(this.name),
    };
  },
});

// A quote holds paragraphs only (PP5.2); Mod+Shift+B and `> ` make one (PP5.9).
const PostBlockquote = Blockquote.extend({ content: 'paragraph+' });

// `---` makes one (PP5.9).
const PostHorizontalRule = HorizontalRule;

export const CalloutBlock = Node.create({
  name: 'callout',
  group: 'block',
  content: '(paragraph | bulletList | orderedList)+',
  defining: true,
  addAttributes() {
    return {
      kind: {
        isRequired: true,
        rendered: false,
        validate: mustBeOneOf(CALLOUT_KINDS),
        parseHTML: (element: HTMLElement) => element.getAttribute('data-callout'),
      },
    };
  },
  parseHTML() {
    return [
      {
        tag: 'div[data-callout]',
        getAttrs: (element) =>
          (CALLOUT_KINDS as readonly string[]).includes(element.getAttribute('data-callout') ?? '')
            ? null
            : false,
      },
    ];
  },
  renderHTML({ node }) {
    const kind = node.attrs['kind'] as CalloutKind;
    return [
      'div',
      {
        class: 'ppa-callout',
        'data-callout': kind,
        // The kind is drawn from data-label, so it is said once, with the words, and is never part of them.
        'data-label': CALLOUT_WORDS[kind],
      },
      0,
    ];
  },
});

/**
 * A photo, gallery, video, or recipe card in the editor: shown by what it is and what it holds, selected and changed in
 * its dialog, never typed into. The pictures themselves arrive with the media library and the page's rendering (PP6,
 * PP7).
 */
function labelled(block: string, kind: string, detail: string, data: Record<string, string>) {
  return [
    'figure',
    { class: 'ppa-block-atom', 'data-block': block, ...data },
    ['span', { class: 'ppa-block-atom__kind' }, kind],
    ['span', { class: 'ppa-block-atom__detail' }, detail],
  ] as const;
}

const atom = { group: 'block', atom: true, selectable: true, draggable: false } as const;

export const ImageBlock = Node.create({
  name: 'image',
  ...atom,
  addAttributes() {
    return {
      mediaId: {
        isRequired: true,
        rendered: false,
        validate: mustBeString,
        parseHTML: (element: HTMLElement) => element.getAttribute('data-media-id'),
      },
      alt: {
        isRequired: true,
        rendered: false,
        validate: mustBeString,
        parseHTML: (element: HTMLElement) => element.getAttribute('data-alt') ?? '',
      },
    };
  },
  parseHTML() {
    // Only this editor's own copy of a photo block. A pasted web image is dropped (MED-001); PP5.8 may offer to upload it.
    return [
      {
        tag: 'figure[data-block="image"]',
        getAttrs: (element) => (element.hasAttribute('data-media-id') ? null : false),
      },
    ];
  },
  renderHTML({ node }) {
    const { mediaId, alt } = node.attrs as BlockImage;
    return labelled('image', BLOCK_WORDS.image, alt === '' ? BLOCK_WORDS.imageWithoutAlt : alt, {
      'data-media-id': mediaId,
      'data-alt': alt,
    });
  },
});

export const GalleryBlock = Node.create({
  name: 'gallery',
  ...atom,
  addAttributes() {
    return {
      images: {
        isRequired: true,
        rendered: false,
        validate: (value: unknown) => {
          if (!Array.isArray(value) || !value.every(isBlockImage)) {
            throw new RangeError('Expected a list of photos.');
          }
        },
        parseHTML: (element: HTMLElement) => readImages(element.getAttribute('data-images')),
      },
    };
  },
  parseHTML() {
    return [
      {
        tag: 'figure[data-block="gallery"]',
        getAttrs: (element) => (readImages(element.getAttribute('data-images')) ? null : false),
      },
    ];
  },
  renderHTML({ node }) {
    const images = node.attrs['images'] as readonly BlockImage[];
    const count = images.length === 1 ? '1 photo' : `${images.length} photos`;
    return labelled('gallery', BLOCK_WORDS.gallery, count, {
      'data-images': JSON.stringify(images),
    });
  },
});

export const VideoBlock = Node.create({
  name: 'video',
  ...atom,
  addAttributes() {
    return {
      provider: {
        isRequired: true,
        rendered: false,
        validate: mustBeOneOf(VIDEO_PROVIDERS),
        parseHTML: (element: HTMLElement) => element.getAttribute('data-provider'),
      },
      videoId: {
        isRequired: true,
        rendered: false,
        validate: mustBeString,
        parseHTML: (element: HTMLElement) => element.getAttribute('data-video-id'),
      },
    };
  },
  parseHTML() {
    // A host and an id: from this editor's own copy, or read from an allow-listed embed's address (PP5.9). Any other
    // iframe is dropped, and none is ever kept as one.
    return [
      {
        tag: 'iframe[src]',
        getAttrs: (element) => {
          const reading = readVideo(element.getAttribute('src'));
          return reading.ok ? { ...reading.video } : false;
        },
      },
      {
        tag: 'figure[data-block="video"]',
        getAttrs: (element) =>
          (VIDEO_PROVIDERS as readonly string[]).includes(
            element.getAttribute('data-provider') ?? '',
          ) && element.hasAttribute('data-video-id')
            ? null
            : false,
      },
    ];
  },
  renderHTML({ node }) {
    const provider = node.attrs['provider'] as VideoProvider;
    return labelled(
      'video',
      BLOCK_WORDS.video,
      `${VIDEO_WORDS[provider]}, ${String(node.attrs['videoId'])}`,
      {
        'data-provider': provider,
        'data-video-id': String(node.attrs['videoId']),
      },
    );
  },
});

export const RecipeCardBlock = Node.create({
  name: 'recipeCard',
  ...atom,
  addAttributes() {
    return {
      recipeId: {
        isRequired: true,
        rendered: false,
        validate: mustBeString,
        parseHTML: (element: HTMLElement) => element.getAttribute('data-recipe-id'),
      },
    };
  },
  parseHTML() {
    return [
      {
        tag: 'figure[data-block="recipeCard"]',
        getAttrs: (element) => (element.hasAttribute('data-recipe-id') ? null : false),
      },
    ];
  },
  renderHTML({ node }) {
    return labelled('recipeCard', BLOCK_WORDS.recipeCard, BLOCK_WORDS.recipeCardDetail, {
      'data-recipe-id': String(node.attrs['recipeId']),
    });
  },
});

/** The recipe card in the editor names its recipe by title once the screen has it (PP5.10); copied, it is `renderHTML`'s. */
function recipeCardView(hooks: PostSchemaHooks): AnyExtension {
  return RecipeCardBlock.extend({
    addNodeView() {
      return ({ node }) => {
        const dom = document.createElement('figure');
        dom.className = 'ppa-block-atom';
        dom.dataset['block'] = 'recipeCard';
        const kind = document.createElement('span');
        kind.className = 'ppa-block-atom__kind';
        kind.textContent = BLOCK_WORDS.recipeCard;
        const detail = document.createElement('span');
        detail.className = 'ppa-block-atom__detail';
        dom.append(kind, detail);
        let current = node;
        const draw = () => {
          const id = String(current.attrs['recipeId']);
          dom.dataset['recipeId'] = id;
          detail.textContent = hooks.recipeTitle(id) ?? BLOCK_WORDS.recipeCardDetail;
        };
        draw();
        hooks.recipeViews.add(draw);
        return {
          dom,
          update: (updated) => {
            if (updated.type !== current.type) {
              return false;
            }
            current = updated;
            draw();
            return true;
          },
          ignoreMutation: () => true,
          destroy: () => {
            hooks.recipeViews.delete(draw);
          },
        };
      };
    },
  });
}

function editorKeys(hooks: PostSchemaHooks): AnyExtension {
  return Extension.create({
    name: 'editorKeys',
    addKeyboardShortcuts(): Record<string, KeyboardShortcutCommand> {
      return {
        'Mod-k': ({ editor }) => {
          // Where no link can go (a heading, a photo), the key is the browser's again.
          const linkable =
            editor.isActive('link') ||
            editor.can().setMark('link', { href: 'https://example.com/' });
          if (!editor.isEditable || !linkable) {
            return false;
          }
          hooks.onLinkRequest();
          return true;
        },
        'Alt-F10': () => {
          hooks.onToolbarRequest();
          return true;
        },
        Enter: ({ editor }) => {
          const { selection } = editor.state;
          if (
            !editor.isEditable ||
            !(selection instanceof NodeSelection) ||
            !isSettingsBlock(selection.node.type.name)
          ) {
            return false;
          }
          hooks.onBlockSettings();
          return true;
        },
      };
    },
    addProseMirrorPlugins() {
      return [
        new Plugin({
          key: new PluginKey('blockSettings'),
          props: {
            handleDoubleClickOn: (view, _position, node, nodePosition, _event, direct) => {
              if (!direct || !view.editable || !isSettingsBlock(node.type.name)) {
                return false;
              }
              view.dispatch(
                view.state.tr.setSelection(NodeSelection.create(view.state.doc, nodePosition)),
              );
              hooks.onBlockSettings();
              return true;
            },
          },
        }),
      ];
    },
  });
}

/** Every extension a post's editor is built from. PP10 builds the site-page kind from the same parts. */
export function postExtensions(hooks: PostSchemaHooks = NO_HOOKS): AnyExtension[] {
  return [
    Document,
    Text,
    Paragraph,
    PostHeading,
    LinkMark,
    Bold,
    Italic,
    PostBulletList,
    PostOrderedList,
    PostListItem,
    PostBlockquote,
    CalloutBlock,
    ImageBlock,
    GalleryBlock,
    VideoBlock,
    recipeCardView(hooks),
    PostHorizontalRule,
    UndoRedo,
    Gapcursor,
    Placeholder.configure({ placeholder: hooks.placeholder }),
    editorKeys(hooks),
  ];
}
