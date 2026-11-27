import {
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  input,
  output,
} from '@angular/core';
import {
  PpButton,
  PpDropdown,
  PpDropdownItem,
  PpIcon,
  PpIconButton,
  PpToolbar,
} from '@pantrypress/ui';
import { mediaQuery } from '../../../core/layout/media-query';
import { BLOCK_DOCUMENT_LIMITS, type CalloutKind } from '../../../core/posts/block-document';
import {
  type BlockEditorCommand,
  type BlockEditorState,
  COMPACT_TOOLBAR,
  TEXT_STYLES,
  type TextStyle,
} from './block-editor-handle';

/** What the Insert menu adds. A callout wraps the words where the cursor is; the rest are blocks of their own. */
export type InsertKind =
  'image' | 'gallery' | 'video' | 'recipeCard' | 'horizontalRule' | CalloutKind;

const STYLE_WORDS: Readonly<Record<TextStyle, { label: string; key: string }>> = {
  paragraph: { label: 'Text', key: '0' },
  heading: { label: 'Heading', key: '2' },
  subheading: { label: 'Subheading', key: '3' },
};

/** What the button for the selected block says (PP5.8 to PP5.10). */
const EDIT_WORDS = {
  image: 'Edit photo',
  gallery: 'Edit gallery',
  video: 'Edit video',
  recipeCard: 'Change recipe card',
} as const;

/**
 * The block editor's formatting row and Insert menu (PP5.7, PP5.9). Formatting is one ARIA toolbar - one tab stop, the
 * arrow keys inside, Alt+F10 from the words and Escape back - and Insert sits after it as a plain disclosure, so its items
 * are ordinary buttons in the tab order rather than hidden members of the toolbar. With a photo, gallery, video, or
 * recipe card selected, a button to change it follows.
 *
 * At a phone's width (\`COMPACT_TOOLBAR\`) the formatting is a Format menu instead - the same commands, each a button
 * saying \`aria-pressed\` - before Insert, with Undo and Redo, which are history rather than formatting, left in reach at
 * the row's end. Alt+F10 then goes to Format's button. The row is one line, so it stays at the top of the window.
 */
@Component({
  selector: 'ppa-block-editor-toolbar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PpButton, PpDropdown, PpDropdownItem, PpIcon, PpIconButton, PpToolbar],
  template: `
    @let tools = state();
    @if (compact()) {
      <!-- A phone: the formatting is one Format menu. A press in it keeps focus, and so the selection and the
           keyboard, in the text box. -->
      <pp-dropdown
        class="format"
        label="Format"
        size="sm"
        variant="quiet"
        (mousedown)="keepFocus($event)"
      >
        @for (style of styles; track style) {
          <button
            pp-dropdown-item
            [disabled]="!tools?.styles?.[style]?.enabled"
            [attr.aria-pressed]="!!tools?.styles?.[style]?.active"
            [attr.aria-keyshortcuts]="modAria() + '+Alt+' + styleWords[style].key"
            (click)="apply.emit({ kind: 'text-style', style })"
          >
            {{ styleWords[style].label }}
          </button>
        }
        <button
          pp-dropdown-item
          [disabled]="!tools?.bold?.enabled"
          [attr.aria-pressed]="!!tools?.bold?.active"
          [attr.aria-keyshortcuts]="modAria() + '+B'"
          (click)="apply.emit({ kind: 'bold' })"
        >
          <pp-icon name="bold" />Bold
        </button>
        <button
          pp-dropdown-item
          [disabled]="!tools?.italic?.enabled"
          [attr.aria-pressed]="!!tools?.italic?.active"
          [attr.aria-keyshortcuts]="modAria() + '+I'"
          (click)="apply.emit({ kind: 'italic' })"
        >
          <pp-icon name="italic" />Italic
        </button>
        <button
          pp-dropdown-item
          aria-haspopup="dialog"
          [disabled]="!tools?.link?.enabled"
          [attr.aria-pressed]="!!tools?.link?.active"
          [attr.aria-keyshortcuts]="modAria() + '+K'"
          (click)="link.emit()"
        >
          <pp-icon name="link" />Link
        </button>
        <button
          pp-dropdown-item
          [disabled]="!tools?.bulletList?.enabled"
          [attr.aria-pressed]="!!tools?.bulletList?.active"
          [attr.aria-keyshortcuts]="modAria() + '+Shift+8'"
          (click)="apply.emit({ kind: 'bullet-list' })"
        >
          <pp-icon name="list-bulleted" />Bulleted list
        </button>
        <button
          pp-dropdown-item
          [disabled]="!tools?.orderedList?.enabled"
          [attr.aria-pressed]="!!tools?.orderedList?.active"
          [attr.aria-keyshortcuts]="modAria() + '+Shift+7'"
          (click)="apply.emit({ kind: 'ordered-list' })"
        >
          <pp-icon name="list-numbered" />Numbered list
        </button>
        <button
          pp-dropdown-item
          [disabled]="!tools?.quote?.enabled"
          [attr.aria-pressed]="!!tools?.quote?.active"
          [attr.aria-keyshortcuts]="modAria() + '+Shift+B'"
          (click)="apply.emit({ kind: 'quote' })"
        >
          <pp-icon name="quote" />Quote
        </button>
      </pp-dropdown>
    } @else {
      <pp-toolbar
        #bar
        class="bar"
        label="Formatting"
        [attr.aria-controls]="controls()"
        (mousedown)="keepFocus($event)"
      >
        @for (style of styles; track style) {
          <button
            pp-button
            variant="quiet"
            size="sm"
            [disabled]="!tools?.styles?.[style]?.enabled"
            [attr.aria-pressed]="!!tools?.styles?.[style]?.active"
            [attr.aria-keyshortcuts]="modAria() + '+Alt+' + styleWords[style].key"
            (click)="apply.emit({ kind: 'text-style', style })"
          >
            {{ styleWords[style].label }}
          </button>
        }
        <span class="divider" aria-hidden="true"></span>
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Bold"
          [disabled]="!tools?.bold?.enabled"
          [attr.aria-pressed]="!!tools?.bold?.active"
          [attr.aria-keyshortcuts]="modAria() + '+B'"
          (click)="apply.emit({ kind: 'bold' })"
        >
          <pp-icon name="bold" />
        </button>
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Italic"
          [disabled]="!tools?.italic?.enabled"
          [attr.aria-pressed]="!!tools?.italic?.active"
          [attr.aria-keyshortcuts]="modAria() + '+I'"
          (click)="apply.emit({ kind: 'italic' })"
        >
          <pp-icon name="italic" />
        </button>
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Link"
          aria-haspopup="dialog"
          [disabled]="!tools?.link?.enabled"
          [attr.aria-pressed]="!!tools?.link?.active"
          [attr.aria-keyshortcuts]="modAria() + '+K'"
          (click)="link.emit()"
        >
          <pp-icon name="link" />
        </button>
        <span class="divider" aria-hidden="true"></span>
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Bulleted list"
          [disabled]="!tools?.bulletList?.enabled"
          [attr.aria-pressed]="!!tools?.bulletList?.active"
          [attr.aria-keyshortcuts]="modAria() + '+Shift+8'"
          (click)="apply.emit({ kind: 'bullet-list' })"
        >
          <pp-icon name="list-bulleted" />
        </button>
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Numbered list"
          [disabled]="!tools?.orderedList?.enabled"
          [attr.aria-pressed]="!!tools?.orderedList?.active"
          [attr.aria-keyshortcuts]="modAria() + '+Shift+7'"
          (click)="apply.emit({ kind: 'ordered-list' })"
        >
          <pp-icon name="list-numbered" />
        </button>
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Quote"
          [disabled]="!tools?.quote?.enabled"
          [attr.aria-pressed]="!!tools?.quote?.active"
          [attr.aria-keyshortcuts]="modAria() + '+Shift+B'"
          (click)="apply.emit({ kind: 'quote' })"
        >
          <pp-icon name="quote" />
        </button>
        <span class="divider" aria-hidden="true"></span>
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Undo"
          [disabled]="!tools?.canUndo"
          [attr.aria-keyshortcuts]="modAria() + '+Z'"
          (click)="apply.emit({ kind: 'undo' })"
        >
          <pp-icon name="undo" />
        </button>
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Redo"
          [disabled]="!tools?.canRedo"
          [attr.aria-keyshortcuts]="modAria() + '+Shift+Z'"
          (click)="apply.emit({ kind: 'redo' })"
        >
          <pp-icon name="redo" />
        </button>
      </pp-toolbar>
    }

    @if (tools?.canInsert) {
      <pp-dropdown label="Insert" size="sm" variant="quiet" align="auto" caption="Add to the post">
        <button pp-dropdown-item (click)="insert.emit('image')">Photo</button>
        <button pp-dropdown-item (click)="insert.emit('gallery')">Gallery</button>
        <button pp-dropdown-item (click)="insert.emit('video')">Video</button>
        <button pp-dropdown-item [disabled]="recipeCardsFull()" (click)="insert.emit('recipeCard')">
          {{
            recipeCardsFull() ? 'Recipe card (a post holds ' + maxRecipeCards + ')' : 'Recipe card'
          }}
        </button>
        <button pp-dropdown-item [disabled]="!tools?.canCallout" (click)="insert.emit('tip')">
          {{ calloutWords('tip') }}
        </button>
        <button pp-dropdown-item [disabled]="!tools?.canCallout" (click)="insert.emit('note')">
          {{ calloutWords('note') }}
        </button>
        <button pp-dropdown-item (click)="insert.emit('horizontalRule')">Divider</button>
      </pp-dropdown>
    }
    @if (compact()) {
      <!-- Undo and Redo stay in reach beside the two menus: they are history, not formatting. -->
      <pp-toolbar
        class="history"
        label="Undo and redo"
        [attr.aria-controls]="controls()"
        (mousedown)="keepFocus($event)"
      >
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Undo"
          [disabled]="!tools?.canUndo"
          [attr.aria-keyshortcuts]="modAria() + '+Z'"
          (click)="apply.emit({ kind: 'undo' })"
        >
          <pp-icon name="undo" />
        </button>
        <button
          pp-icon-button
          variant="quiet"
          size="sm"
          label="Redo"
          [disabled]="!tools?.canRedo"
          [attr.aria-keyshortcuts]="modAria() + '+Shift+Z'"
          (click)="apply.emit({ kind: 'redo' })"
        >
          <pp-icon name="redo" />
        </button>
      </pp-toolbar>
    }
    @if (tools?.block; as block) {
      @if (tools?.canInsert) {
        <button pp-button size="sm" aria-haspopup="dialog" (click)="editBlock.emit()">
          {{ editWords[block.type] }}
        </button>
      }
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
      align-items: center;
      padding: var(--space-1);
      border: 1px solid var(--line);
      border-radius: var(--r);
      background: var(--surface);
    }
    .bar {
      flex: 1 1 auto;
    }
    /*
     * A phone: Format, Insert, and Undo and Redo at the far end, in one row, with a block's own button on the row
     * below when there is one. The row stays at the top of the window while the post scrolls under it, within the
     * editor's own box only, so it covers nothing outside the post, and the engine keeps the caret clear of it. The full
     * row never sticks: at a high zoom it wraps, and could be taller than the room left to write in.
     */
    :host(.compact) {
      position: sticky;
      inset-block-start: 0;
      z-index: 2;
      gap: var(--space-1);
    }
    .history {
      margin-inline-start: auto;
    }
    .divider {
      inline-size: 1px;
      block-size: var(--control-h-sm);
      margin-inline: var(--space-1);
      background: var(--line);
    }
  `,
  // Escape anywhere in the row - the toolbar, Insert, the block's button - goes back to the words.
  host: {
    '[hidden]': 'hidden()',
    '[class.compact]': 'compact()',
    '(keydown.escape)': 'escaped($event)',
  },
})
export class BlockEditorToolbar {
  /** A phone's width: the formatting is a Format menu rather than a row of buttons; the tests' document is wide. */
  protected readonly compact = mediaQuery(COMPACT_TOOLBAR, false);
  readonly state = input<BlockEditorState | null>(null);
  /** The id of the text box the toolbar acts on. */
  readonly controls = input.required<string>();
  readonly modAria = input<'Control' | 'Meta'>('Control');
  readonly hidden = input(false);

  readonly apply = output<BlockEditorCommand>();
  readonly link = output<void>();
  readonly insert = output<InsertKind>();
  readonly editBlock = output<void>();
  readonly escape = output<Event>();

  protected readonly styles = TEXT_STYLES;
  protected readonly styleWords = STYLE_WORDS;
  protected readonly editWords = EDIT_WORDS;
  protected readonly maxRecipeCards = BLOCK_DOCUMENT_LIMITS.maxRecipeCards;
  protected readonly recipeCardsFull = computed(
    () => (this.state()?.recipeIds.length ?? 0) >= BLOCK_DOCUMENT_LIMITS.maxRecipeCards,
  );

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected escaped(event: Event): void {
    // An open Insert menu takes Escape first, to close itself and put focus back on its button.
    const menuOpen =
      this.host.nativeElement.querySelector('pp-dropdown .popup:not([hidden])') !== null;
    if (!menuOpen) {
      this.escape.emit(event);
    }
  }

  /** What a callout item says: put the words in a box of that kind, change the box to it, or take them out of it. */
  protected calloutWords(kind: CalloutKind): string {
    const current = this.state()?.callout ?? null;
    const name = kind === 'tip' ? 'tip' : 'note';
    if (current === kind) {
      return `Take out of the ${name} box`;
    }
    return current === null ? `${kind === 'tip' ? 'Tip' : 'Note'} box` : `Make it a ${name} box`;
  }

  /** Alt+F10: the toolbar's tab stop, or its first button that can be used. */
  focusFirst(): void {
    if (this.compact()) {
      // A phone's Format menu is where the formatting is; its button takes focus.
      this.host.nativeElement.querySelector<HTMLElement>('.format > button')?.focus();
      return;
    }
    const bar = this.host.nativeElement.querySelector('[role="toolbar"]');
    const stop =
      bar?.querySelector<HTMLElement>('button[tabindex="0"]:not([disabled])') ??
      bar?.querySelector<HTMLElement>('button:not([disabled])');
    stop?.focus();
  }

  /** A press on a formatting button keeps focus, and so the selection, in the text box. */
  protected keepFocus(event: MouseEvent): void {
    if ((event.target as Element | null)?.closest('button')) {
      event.preventDefault();
    }
  }
}
