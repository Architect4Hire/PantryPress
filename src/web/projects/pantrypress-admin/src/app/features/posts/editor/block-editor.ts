import {
  afterNextRender,
  booleanAttribute,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  InjectionToken,
  input,
  output,
  signal,
  untracked,
  viewChild,
  ViewEncapsulation,
} from '@angular/core';
import { PpButton, PpFieldMessage, PpNotice, PpProgress } from '@pantrypress/ui';
import type { BlockDocument } from '../../../core/posts/block-document';
import { RECIPE_NOT_FOUND_CODE, RecipesClient } from '../../../core/recipes/recipes-client';
import type {
  BlockEditorCommand,
  BlockEditorHandle,
  BlockEditorState,
  CreateBlockEditor,
  SelectedBlock,
} from './block-editor-handle';
import { BlockEditorToolbar, type InsertKind } from './block-editor-toolbar';
import { LinkDialog } from './link-dialog';
import { PhotoDialog } from './photo-dialog';
import { type ChosenRecipe, RecipeCardDialog } from './recipe-card-dialog';
import { sameJson } from './same-json';
import { VideoDialog } from './video-dialog';

/**
 * How the editor's code is fetched: a dynamic import, so TipTap and ProseMirror are one lazy chunk of their own. A test
 * provides its own to see the loading and failed states.
 */
export const BLOCK_EDITOR_LOADER = new InjectionToken<() => Promise<CreateBlockEditor>>(
  'BLOCK_EDITOR_LOADER',
  {
    providedIn: 'root',
    factory: () => () => import('./block-editor-engine').then((engine) => engine.createBlockEditor),
  },
);

type Phase = 'loading' | 'ready' | 'failed';

/** Which dialog is open: one at a time. */
type Asking = 'link' | 'photo' | 'video' | 'recipeCard' | null;

/** What a recipe card says when its recipe is not one of the site's. */
export const NOT_THIS_SITES_RECIPE = "Not one of this blog's recipes";

let nextEditor = 0;

/**
 * The block editor (POST-001, POST-002; PP5.7 to PP5.10): a post's body as one named, multi-line text box with a
 * formatting toolbar and an Insert menu. It loads TipTap when it opens, so the code arrives only on a screen that edits a
 * post, and says so while it does. It gives back the post as a `BlockDocument` after every change (`documentChange`);
 * saving is the screen's (PP5.11). A post holding something the editor cannot show is shown read-only with a notice,
 * never rewritten.
 *
 * Photos, galleries, videos, and recipe cards are added from Insert and changed in a dialog - from the button that
 * appears when one is selected, Enter, or a double click - so every block is reached by keyboard and nothing is
 * drag-only. A recipe card names its recipe by title, read once per recipe from the site's recipes.
 *
 * Keyboard: Alt+F10 goes to the toolbar (one tab stop; arrow keys, Home, and End move in it) and Escape comes back;
 * Mod+B, Mod+I, Mod+K; Mod+Shift+8 and Mod+Shift+7 for lists, Mod+Shift+B for a quote; Mod+Z, Mod+Shift+Z, and Mod+Y;
 * Mod+Alt+0, 2, and 3 for text, heading, and subheading. Markdown: `## `, `### `, `- `, `1. `, `> `, `---`, `**words**`,
 * `*words*`.
 *
 * Styles are not encapsulated: the surface's elements are ProseMirror's, never Angular's, so every rule is under
 * `ppa-block-editor`.
 */
@Component({
  selector: 'ppa-block-editor',
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [
    PpButton,
    PpFieldMessage,
    PpNotice,
    PpProgress,
    BlockEditorToolbar,
    LinkDialog,
    PhotoDialog,
    RecipeCardDialog,
    VideoDialog,
  ],
  templateUrl: './block-editor.html',
  styleUrl: './block-editor.css',
})
export class BlockEditor {
  /** The post's body, or null for a new one. A different document given later replaces what is shown. */
  readonly document = input<BlockDocument | null>(null);
  /** The text box's name, read aloud. */
  readonly label = input.required<string>();
  /** A post that cannot be changed: its words can still be read, selected, and copied. */
  readonly readonly = input(false, { transform: booleanAttribute });
  readonly placeholder = input('Start writing…');
  /** The site the post is on: where photos and recipes are found. Without one, none are offered. */
  readonly siteSlug = input<string | null>(null);
  /** What the server refused in the body, in its words: shown under the text box, which it then describes. */
  readonly error = input<string | null>(null);

  /** The post's body after every change the person makes. */
  readonly documentChange = output<BlockDocument>();

  private readonly recipes = inject(RecipesClient);

  protected readonly id = `ppa-block-editor-${++nextEditor}`;
  protected readonly surfaceId = `${this.id}-surface`;
  protected readonly hintId = `${this.id}-hint`;
  protected readonly labelId = `${this.id}-label`;
  protected readonly errorId = `${this.id}-error`;

  protected readonly phase = signal<Phase>('loading');
  protected readonly faithful = signal(true);
  protected readonly state = signal<BlockEditorState | null>(null);
  /** The modifier key's name on this device, for the hint and `aria-keyshortcuts`. */
  protected readonly mod = signal<'Ctrl' | 'Cmd'>('Ctrl');
  protected readonly modAria = computed(() => (this.mod() === 'Cmd' ? 'Meta' : 'Control'));

  protected readonly asking = signal<Asking>(null);
  /** The block a dialog is changing; null when it adds one. */
  protected readonly editing = signal<SelectedBlock | null>(null);
  protected readonly photoKind = signal<'image' | 'gallery'>('image');

  protected readonly editingRecipe = computed(() => {
    const block = this.editing();
    return block?.type === 'recipeCard' ? block.recipeId : null;
  });

  private readonly mount = viewChild.required<ElementRef<HTMLElement>>('mount');
  private readonly toolbar = viewChild(BlockEditorToolbar);
  private readonly loader = inject(BLOCK_EDITOR_LOADER);
  private create: CreateBlockEditor | null = null;
  private handle: BlockEditorHandle | null = null;
  private destroyed = false;
  /** Recipe titles by id, read once each for the cards. */
  private readonly titles = new Map<string, string>();
  private readonly asked = new Set<string>();

  private readonly attributes = computed<Readonly<Record<string, string>>>(() => ({
    id: this.surfaceId,
    class: 'ppa-block-editor__surface',
    role: 'textbox',
    'aria-multiline': 'true',
    'aria-labelledby': this.labelId,
    'aria-describedby': this.error() ? `${this.hintId} ${this.errorId}` : this.hintId,
    'aria-invalid': this.error() ? 'true' : 'false',
    'aria-readonly': String(this.readonly() || !this.faithful()),
    spellcheck: 'true',
  }));

  constructor() {
    afterNextRender(() => {
      this.mod.set(/Mac|iPhone|iPad/.test(navigator.userAgent) ? 'Cmd' : 'Ctrl');
      void this.load();
    });

    // A different document from the screen replaces what is shown; the editor's own changes come back equal.
    effect(() => {
      const document = this.document();
      untracked(() => {
        if (document !== null && this.handle && !sameJson(this.handle.document(), document)) {
          this.openEditor();
        }
      });
    });
    effect(() => {
      const editable = !this.readonly();
      untracked(() => this.handle?.setEditable(editable));
    });
    effect(() => {
      const attributes = this.attributes();
      untracked(() => this.handle?.setAttributes(attributes));
    });
    // Each recipe a card names is asked for once, for its title.
    effect(() => {
      const ids = this.state()?.recipeIds ?? [];
      const slug = this.siteSlug();
      untracked(() => {
        for (const id of ids) {
          if (slug !== null && !this.asked.has(id)) {
            this.asked.add(id);
            void this.readTitle(slug, id);
          }
        }
      });
    });

    inject(DestroyRef).onDestroy(() => {
      this.destroyed = true;
      this.handle?.destroy();
      this.handle = null;
    });
  }

  /** Fetches the editor's code, or says it could not; Try again asks once more. */
  protected async load(): Promise<void> {
    this.phase.set('loading');
    try {
      this.create = await this.loader();
    } catch {
      if (!this.destroyed) {
        this.phase.set('failed');
      }
      return;
    }
    if (!this.destroyed) {
      this.openEditor();
    }
  }

  private openEditor(): void {
    if (!this.create) {
      return;
    }
    this.handle?.destroy();
    this.mount().nativeElement.replaceChildren();
    const handle = this.create({
      mount: this.mount().nativeElement,
      document: untracked(this.document),
      editable: !untracked(this.readonly),
      attributes: untracked(this.attributes),
      placeholder: untracked(this.placeholder),
      onChange: (document) => this.documentChange.emit(document),
      onState: (state) => this.state.set(state),
      onLinkRequest: () => this.askForLink(),
      onToolbarRequest: () => this.toolbar()?.focusFirst(),
      onBlockSettings: () => this.editBlock(),
    });
    this.handle = handle;
    this.faithful.set(handle.faithful);
    // The surface's read-only state follows what loaded.
    handle.setAttributes(untracked(this.attributes));
    handle.setRecipeTitles(this.titles);
    this.state.set(handle.state());
    this.phase.set('ready');
  }

  protected run(command: BlockEditorCommand): void {
    this.handle?.run(command);
  }

  protected askForLink(): void {
    if (!this.state()?.link.enabled) {
      return;
    }
    this.ask('link', null);
  }

  protected setLink(href: string): void {
    this.run({ kind: 'set-link', href });
  }

  protected removeLink(): void {
    this.run({ kind: 'remove-link' });
  }

  /**
   * A choice from the Insert menu. The menu puts focus back on its button as it closes, so what follows waits a turn and
   * starts from the text box: a dialog then gives focus back to the words when it closes.
   */
  protected insert(kind: InsertKind): void {
    setTimeout(() => {
      if (kind === 'tip' || kind === 'note') {
        this.run({ kind: 'callout', callout: kind });
      } else if (kind === 'horizontalRule') {
        this.run({ kind: 'insert', block: { type: 'horizontalRule' } });
      } else if (kind === 'image' || kind === 'gallery') {
        this.photoKind.set(kind);
        this.ask('photo', null);
      } else {
        this.ask(kind, null);
      }
    });
  }

  /** The selected photo, gallery, video, or recipe card, in its dialog. */
  protected editBlock(): void {
    const block = this.state()?.block ?? null;
    if (block === null || !this.state()?.canInsert) {
      return;
    }
    if (block.type === 'image' || block.type === 'gallery') {
      this.photoKind.set(block.type);
      this.ask('photo', block);
    } else {
      this.ask(block.type, block);
    }
  }

  /** What a block's dialog chose: added, or put in place of the block it was opened on. */
  protected placeBlock(block: SelectedBlock): void {
    this.run(this.editing() === null ? { kind: 'insert', block } : { kind: 'update-block', block });
  }

  protected removeBlock(): void {
    this.run({ kind: 'remove-block' });
  }

  protected placeRecipe(chosen: ChosenRecipe): void {
    if (chosen.title !== '') {
      this.titles.set(chosen.recipeId, chosen.title);
      this.asked.add(chosen.recipeId);
      this.handle?.setRecipeTitles(this.titles);
    }
    this.placeBlock({ type: 'recipeCard', recipeId: chosen.recipeId });
  }

  /**
   * Takes the person to the top-level block at `index` (`body.doc.content[index]`): selected, in view, and focused, so an
   * item the readiness check names is found on its block (PP5.13's hand-off). False when the editor is not open yet or
   * has no such block.
   */
  goToBlock(index: number): boolean {
    return this.handle?.goToBlock(index) ?? false;
  }

  /** Escape in the toolbar: back to the words. */
  protected backToText(event: Event): void {
    event.preventDefault();
    this.handle?.focus();
  }

  private ask(dialog: Exclude<Asking, null>, block: SelectedBlock | null): void {
    // From the text box, so closing the dialog brings focus back to the words, where the selection is.
    this.handle?.focus();
    this.editing.set(block);
    this.asking.set(dialog);
  }

  /** A dialog closed itself (Escape, Cancel, or its choice). */
  protected closed(dialog: Exclude<Asking, null>, open: boolean): void {
    if (!open && this.asking() === dialog) {
      this.asking.set(null);
    }
  }

  private async readTitle(slug: string, id: string): Promise<void> {
    const result = await this.recipes.get(slug, id);
    if (this.destroyed) {
      return;
    }
    if (result.ok) {
      const { title, archivedAt } = result.value;
      this.titles.set(id, archivedAt === null ? title : `${title} (archived)`);
    } else if (
      result.problem.code === RECIPE_NOT_FOUND_CODE ||
      result.problem.code === 'not-found'
    ) {
      this.titles.set(id, NOT_THIS_SITES_RECIPE);
    } else {
      // Asked again the next time the card is drawn by a change.
      this.asked.delete(id);
      return;
    }
    this.handle?.setRecipeTitles(this.titles);
  }
}
