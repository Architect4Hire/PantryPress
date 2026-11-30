import type {
  BlockDocument,
  BlockImage,
  CalloutKind,
  VideoProvider,
} from '../../../core/posts/block-document';

/**
 * What the block editor component and its engine say to each other (PP5.7). The component never imports TipTap: it
 * loads `block-editor-engine.ts` when it opens, so TipTap and ProseMirror ride in one lazy chunk of their own and
 * nothing else in the app pulls them in (the ESLint boundary keeps `@tiptap/*` inside this folder's engine files).
 */

/** The text styles the toolbar offers: a paragraph, a level-2 heading, a level-3 heading. */
export type TextStyle = 'paragraph' | 'heading' | 'subheading';

export const TEXT_STYLES: readonly TextStyle[] = ['paragraph', 'heading', 'subheading'];

/**
 * A phone's width, held either way up: the toolbar gathers the formatting into a Format menu, and the row stays at the
 * top of the window while the post scrolls, so the engine keeps the caret clear of it.
 */
export const COMPACT_TOOLBAR = '(max-width: 47.99rem)';

/** One toolbar control's state at the selection: whether it is on, and whether it can be used there. */
export interface ToolState {
  readonly active: boolean;
  readonly enabled: boolean;
}

/** A block that is changed in a dialog rather than typed into, as it is now (PP5.8 to PP5.10). */
export type SelectedBlock =
  | { readonly type: 'image'; readonly image: BlockImage }
  | { readonly type: 'gallery'; readonly images: readonly BlockImage[] }
  | { readonly type: 'video'; readonly provider: VideoProvider; readonly videoId: string }
  | { readonly type: 'recipeCard'; readonly recipeId: string };

/** A block the Insert menu or a dialog adds: put after the block the cursor is in, or in place of an empty paragraph. */
export type NewBlock = SelectedBlock | { readonly type: 'horizontalRule' };

/** Where the selection stands, for the toolbar. */
export interface BlockEditorState {
  readonly styles: Readonly<Record<TextStyle, ToolState>>;
  readonly bold: ToolState;
  readonly italic: ToolState;
  readonly link: ToolState;
  /** The address of the link at the selection, if there is one. */
  readonly href: string | null;
  /** Whether something is selected, so a new link wraps it rather than adding the address as its own words. */
  readonly hasSelection: boolean;
  readonly bulletList: ToolState;
  readonly orderedList: ToolState;
  readonly quote: ToolState;
  /** The kind of callout the selection is in, if any. */
  readonly callout: CalloutKind | null;
  /** Whether the selection can be put in a callout (or taken out of the one it is in). */
  readonly canCallout: boolean;
  /** The photo, gallery, video, or recipe card selected, if one is. */
  readonly block: SelectedBlock | null;
  /** The recipes the post's cards name, in order: a post holds at most `maxRecipeCards`. */
  readonly recipeIds: readonly string[];
  /** Whether a block can be added: the post can be changed. */
  readonly canInsert: boolean;
  readonly canUndo: boolean;
  readonly canRedo: boolean;
}

export type BlockEditorCommand =
  | { readonly kind: 'text-style'; readonly style: TextStyle }
  | { readonly kind: 'bold' }
  | { readonly kind: 'italic' }
  /** `href` is already read by `readLink`, so it is one the server accepts. */
  | { readonly kind: 'set-link'; readonly href: string }
  | { readonly kind: 'remove-link' }
  | { readonly kind: 'bullet-list' }
  | { readonly kind: 'ordered-list' }
  | { readonly kind: 'quote' }
  /** Puts the selection in a callout of this kind, changes the callout it is in to it, or takes it out of one of it. */
  | { readonly kind: 'callout'; readonly callout: CalloutKind }
  | { readonly kind: 'insert'; readonly block: NewBlock }
  /** Replaces the selected photo, gallery, video, or recipe card with this one of the same type. */
  | { readonly kind: 'update-block'; readonly block: SelectedBlock }
  | { readonly kind: 'remove-block' }
  | { readonly kind: 'undo' }
  | { readonly kind: 'redo' };

export interface BlockEditorOptions {
  /** Where the editing surface goes. */
  readonly mount: HTMLElement;
  /** The post's body, or null for a new, empty one. */
  readonly document: BlockDocument | null;
  readonly editable: boolean;
  /** The surface's own attributes: its name, its description, its read-only state. */
  readonly attributes: Readonly<Record<string, string>>;
  readonly placeholder: string;
  readonly onChange: (document: BlockDocument) => void;
  readonly onState: (state: BlockEditorState) => void;
  /** Mod+K: the person asked to add or change a link. */
  readonly onLinkRequest: () => void;
  /** Alt+F10: the person asked to go to the toolbar. */
  readonly onToolbarRequest: () => void;
  /** Enter or a double click on a selected photo, gallery, video, or recipe card: change it. */
  readonly onBlockSettings?: () => void;
}

export interface BlockEditorHandle {
  /**
   * Whether the editor holds the document exactly as it was given. False when it held something the editor cannot show
   * (a block it does not know, a block out of place, an attribute it has no place for): it then shows what it could and
   * must not be edited or saved, so nothing is quietly rewritten.
   */
  readonly faithful: boolean;
  document(): BlockDocument;
  state(): BlockEditorState;
  /** Runs a toolbar command and puts focus back in the text. False when it could not be applied there. */
  run(command: BlockEditorCommand): boolean;
  setEditable(editable: boolean): void;
  setAttributes(attributes: Readonly<Record<string, string>>): void;
  /** Recipe titles by id, for the cards: drawn again at once. */
  setRecipeTitles(titles: ReadonlyMap<string, string>): void;
  focus(): void;
  /**
   * Selects the top-level block at `index` (`body.doc.content[index]`) - a photo, gallery, video, recipe card, or divider
   * whole, text at its start - scrolls it into view, and puts focus on the text box. False when there is no such block.
   */
  goToBlock(index: number): boolean;
  destroy(): void;
}

export type CreateBlockEditor = (options: BlockEditorOptions) => BlockEditorHandle;
