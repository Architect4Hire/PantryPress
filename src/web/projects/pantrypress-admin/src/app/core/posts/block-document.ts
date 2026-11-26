/**
 * The block document a post's body is held in (POST-001, POST-002; PP5.2): the JSON the editor (TipTap, PP5.7) writes,
 * inside a versioned envelope. The server's `BlockDocumentReader` is the authority and accepts exactly this canonical form:
 * every attribute a node has and none it lacks, no empty `content` or `marks`, marks in the order `link`, `bold`, `italic`,
 * and no two neighbouring text runs with the same marks. These types mirror the .NET contracts in
 * `PantryPress.Domain/Modules/Posts/Contracts`; `BlockDocumentExampleTests` holds the two together through
 * `block-document.examples.ts` and the lists below.
 */

/** The format this app writes. A new format is a new number. */
export const BLOCK_DOCUMENT_VERSION = 1;

/** Every node type, the document and text included. Wire names, never renamed. */
export const BLOCK_TYPES = [
  'doc',
  'text',
  'paragraph',
  'heading',
  'bulletList',
  'orderedList',
  'listItem',
  'blockquote',
  'callout',
  'image',
  'gallery',
  'video',
  'recipeCard',
  'horizontalRule',
] as const;

/** Every mark, in the one order a text node lists them (the editor's schema order). */
export const MARK_TYPES = ['link', 'bold', 'italic'] as const;

/** How much one document may hold (`BlockDocumentLimits`). */
export const BLOCK_DOCUMENT_LIMITS = {
  maxTopLevelBlocks: 1000,
  maxNodes: 20000,
  maxTextLength: 200000,
  maxListDepth: 3,
  maxOrderedListStart: 9999,
  minGalleryImages: 2,
  maxGalleryImages: 24,
  maxRecipeCards: 10,
  maxLinkLength: 2048,
  maxAltLength: 500,
} as const;

export type BlockType = (typeof BLOCK_TYPES)[number];
export type MarkType = (typeof MARK_TYPES)[number];

export interface BlockDocument {
  readonly version: typeof BLOCK_DOCUMENT_VERSION;
  readonly doc: DocNode;
}

export interface DocNode {
  readonly type: 'doc';
  readonly content: NonEmpty<TopLevelBlock>;
}

export type TopLevelBlock =
  | ParagraphNode
  | HeadingNode
  | ListNode
  | BlockquoteNode
  | CalloutNode
  | ImageNode
  | GalleryNode
  | VideoNode
  | RecipeCardNode
  | HorizontalRuleNode;

/**
 * An absolute http, https, or mailto address in printable ASCII, percent-encoded where RFC 3986 requires it (no space,
 * backslash, `"`, `<`, `>`, backtick, `{`, `}`, `|`, or `^`), with no user name before the host. The server checks it.
 */
export interface LinkMark {
  readonly type: 'link';
  readonly attrs: { readonly href: string };
}

export interface BoldMark {
  readonly type: 'bold';
}

export interface ItalicMark {
  readonly type: 'italic';
}

/** Each mark at most once, in schema order: no other list is a canonical one. */
export type Marks =
  | readonly [LinkMark]
  | readonly [BoldMark]
  | readonly [ItalicMark]
  | readonly [LinkMark, BoldMark]
  | readonly [LinkMark, ItalicMark]
  | readonly [BoldMark, ItalicMark]
  | readonly [LinkMark, BoldMark, ItalicMark];

/** A run of text, never empty. `marks` is left out when there are none. */
export interface TextNode {
  readonly type: 'text';
  readonly marks?: Marks;
  readonly text: string;
}

/** A heading's text: one run, with no marks. */
export interface PlainTextNode {
  readonly type: 'text';
  readonly text: string;
}

/** `content` is left out of an empty paragraph. */
export interface ParagraphNode {
  readonly type: 'paragraph';
  readonly content?: NonEmpty<TextNode>;
}

/** Level 2 or 3: the post's title is the page's only level 1. */
export interface HeadingNode {
  readonly type: 'heading';
  readonly attrs: { readonly level: 2 | 3 };
  readonly content?: readonly [PlainTextNode];
}

export interface BulletListNode {
  readonly type: 'bulletList';
  readonly content: NonEmpty<ListItemNode>;
}

export interface OrderedListNode {
  readonly type: 'orderedList';
  readonly attrs: { readonly start: number };
  readonly content: NonEmpty<ListItemNode>;
}

export type ListNode = BulletListNode | OrderedListNode;

/** A paragraph, then at most one nested list (lists nest at most three deep). */
export interface ListItemNode {
  readonly type: 'listItem';
  readonly content: readonly [ParagraphNode] | readonly [ParagraphNode, ListNode];
}

export interface BlockquoteNode {
  readonly type: 'blockquote';
  readonly content: NonEmpty<ParagraphNode>;
}

/** The kinds of callout (`CalloutKind`). Wire names, never renamed. */
export const CALLOUT_KINDS = ['tip', 'note'] as const;

export type CalloutKind = (typeof CALLOUT_KINDS)[number];

export interface CalloutNode {
  readonly type: 'callout';
  readonly attrs: { readonly kind: CalloutKind };
  readonly content: NonEmpty<ParagraphNode | ListNode>;
}

/** A media-library photo (a lower-case GUID) and this post's words for it, which may be empty. */
export interface BlockImage {
  readonly mediaId: string;
  readonly alt: string;
}

export interface ImageNode {
  readonly type: 'image';
  readonly attrs: BlockImage;
}

/** Two to 24 photos, none twice. */
export interface GalleryNode {
  readonly type: 'gallery';
  readonly attrs: { readonly images: readonly BlockImage[] };
}

/** The video hosts a post may embed (`VideoProvider`). Wire names, never renamed. */
export const VIDEO_PROVIDERS = ['youtube', 'vimeo'] as const;

export type VideoProvider = (typeof VIDEO_PROVIDERS)[number];

/** A host and a video id, never an address. */
export interface VideoNode {
  readonly type: 'video';
  readonly attrs: { readonly provider: VideoProvider; readonly videoId: string };
}

/** A reference to one of the site's recipes (a lower-case GUID). Posts only, at the top level. */
export interface RecipeCardNode {
  readonly type: 'recipeCard';
  readonly attrs: { readonly recipeId: string };
}

export interface HorizontalRuleNode {
  readonly type: 'horizontalRule';
}

type NonEmpty<T> = readonly [T, ...T[]];
