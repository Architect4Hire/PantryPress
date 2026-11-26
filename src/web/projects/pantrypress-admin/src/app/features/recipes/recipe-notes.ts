import { DOCUMENT } from '@angular/common';
import {
  afterNextRender,
  ApplicationRef,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  Injector,
  input,
  untracked,
} from '@angular/core';
import { FormArray, FormControl, ReactiveFormsModule } from '@angular/forms';
import { PpButton, PpFieldMessage, PpIconButton, PpTextarea, PpToaster } from '@pantrypress/ui';

/** How many notes a recipe holds, and how long one may be (`RecipeLimits.MaxNotes`, `MaxNoteLength`, PP4.11). */
export const NOTE_LIMITS = { count: 20, length: 2000 } as const;

export type NotesForm = FormArray<FormControl<string>>;

const AT_LIMIT = `A recipe can have up to ${NOTE_LIMITS.count} notes.`;
const KEYS = 'Alt+Up and Alt+Down (Option on a Mac) move a note.';

let instances = 0;

/** Puts the boxes in `array` to hold `notes`, one each, reusing the boxes there are; no edit is counted. */
export function setNotes(array: NotesForm, notes: readonly string[]): void {
  while (array.length > notes.length) {
    array.removeAt(array.length - 1, { emitEvent: false });
  }
  while (array.length < notes.length) {
    array.push(new FormControl('', { nonNullable: true }), { emitEvent: false });
  }
  array.setValue([...notes], { emitEvent: false });
}

/**
 * A recipe's notes (PP4.13a, RCP-001): each in its own box, since one note may run to several lines.
 *
 * - "Add a note" puts a box at the end and focus in it, up to the server's limit, which the card then says.
 * - Every note has Move up, Move down, and Remove, and Alt+Up and Alt+Down work in its box, as an ingredient line does
 *   (PP4.14). Removing a note with words in it offers Undo, for that recipe only: the offer is taken down when the editor
 *   leaves the recipe or the page.
 * - It changes the editor's form directly; the form's change is the edit the autosave saves.
 */
@Component({
  selector: 'ppa-recipe-notes',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PpButton, PpFieldMessage, PpIconButton, PpTextarea, ReactiveFormsModule],
  template: `
    <div
      class="notes"
      role="group"
      [attr.aria-labelledby]="id + '-label'"
      [attr.aria-describedby]="describedBy()"
    >
      <h3 class="label" [id]="id + '-label'">Notes <span class="optional">(optional)</span></h3>
      <p class="hint" [id]="id + '-hint'">
        Tips, swaps, and how to store it. Each note is shown on its own.
        @if (!locked() && array().length > 1) {
          {{ keys }}
        }
      </p>

      @if (array().length === 0) {
        <p class="empty">{{ locked() ? 'No notes.' : 'No notes yet.' }}</p>
      } @else {
        <ol class="items" role="list">
          @for (control of array().controls; track control; let i = $index) {
            <li class="item">
              <div class="row">
                <textarea
                  pp-textarea
                  rows="2"
                  class="box"
                  [id]="boxId(i)"
                  [formControl]="control"
                  [readonly]="locked()"
                  [attr.maxlength]="limits.length"
                  [attr.aria-label]="'Note ' + (i + 1)"
                  [attr.aria-keyshortcuts]="locked() ? null : 'Alt+ArrowUp Alt+ArrowDown'"
                  [aria-describedby]="error(i) ? messageId(i) : undefined"
                  [aria-invalid]="!!error(i)"
                  (keydown)="keydown($event, i)"
                ></textarea>
                @if (!locked()) {
                  <div class="tools">
                    <button
                      pp-icon-button
                      size="sm"
                      variant="quiet"
                      [label]="'Move note ' + (i + 1) + ' up'"
                      [attr.id]="buttonId('up', i)"
                      [disabled]="i === 0"
                      (click)="move(i, 'up', 'button')"
                    >
                      <svg
                        viewBox="0 0 20 20"
                        width="20"
                        height="20"
                        aria-hidden="true"
                        focusable="false"
                      >
                        <path
                          d="M10 15.5v-11M5 9l5-4.5L15 9"
                          fill="none"
                          stroke="currentColor"
                          stroke-width="1.8"
                          stroke-linecap="round"
                          stroke-linejoin="round"
                        />
                      </svg>
                    </button>
                    <button
                      pp-icon-button
                      size="sm"
                      variant="quiet"
                      [label]="'Move note ' + (i + 1) + ' down'"
                      [attr.id]="buttonId('down', i)"
                      [disabled]="i === array().length - 1"
                      (click)="move(i, 'down', 'button')"
                    >
                      <svg
                        viewBox="0 0 20 20"
                        width="20"
                        height="20"
                        aria-hidden="true"
                        focusable="false"
                      >
                        <path
                          d="M10 4.5v11M5 11l5 4.5 5-4.5"
                          fill="none"
                          stroke="currentColor"
                          stroke-width="1.8"
                          stroke-linecap="round"
                          stroke-linejoin="round"
                        />
                      </svg>
                    </button>
                    <button
                      pp-icon-button
                      size="sm"
                      variant="quiet"
                      [label]="'Remove note ' + (i + 1)"
                      (click)="remove(i)"
                    >
                      <svg
                        viewBox="0 0 20 20"
                        width="20"
                        height="20"
                        aria-hidden="true"
                        focusable="false"
                      >
                        <path
                          d="M5 5l10 10M15 5L5 15"
                          fill="none"
                          stroke="currentColor"
                          stroke-width="1.8"
                          stroke-linecap="round"
                        />
                      </svg>
                    </button>
                  </div>
                }
              </div>
              @if (error(i); as message) {
                <pp-field-message class="message" [messageId]="messageId(i)" [message]="message" />
              }
            </li>
          }
        </ol>
      }

      @if (listError(); as message) {
        <pp-field-message class="message" [messageId]="id + '-error'" [message]="message" />
      }

      @if (!locked()) {
        <div class="buttons">
          <button
            pp-button
            size="sm"
            [attr.id]="id + '-add'"
            [disabled]="atLimit()"
            (click)="add()"
          >
            Add a note
          </button>
        </div>
        @if (atLimit()) {
          <p class="hint">{{ atLimitWords }}</p>
        }
      }
    </div>
  `,
  styles: `
    :host {
      display: block;
    }

    .notes {
      display: grid;
      gap: var(--space-3);
    }

    .label {
      margin: 0;
      color: var(--ink);
      font-size: var(--text-2);
      font-weight: 600;
      line-height: var(--leading-1);
    }

    .optional {
      color: var(--muted);
      font-weight: 400;
    }

    .hint,
    .empty {
      margin: 0;
      color: var(--muted);
    }

    .items {
      display: grid;
      gap: var(--space-3);
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .item {
      display: grid;
      gap: var(--space-2);
    }

    .row {
      display: flex;
      gap: var(--space-2);
      align-items: flex-start;
    }

    .box {
      flex: 1 1 auto;
      min-inline-size: 0;
    }

    .tools {
      display: flex;
      flex: 0 0 auto;
      gap: var(--space-1);
    }

    .buttons {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-3);
    }
  `,
})
export class RecipeNotes {
  private readonly toaster = inject(PpToaster);
  private readonly injector = inject(Injector);
  private readonly document = inject(DOCUMENT);
  private readonly app = inject(ApplicationRef);
  private undoToast: number | null = null;

  protected readonly id = `ppa-notes-${(instances += 1)}`;
  protected readonly limits = NOTE_LIMITS;
  protected readonly keys = KEYS;
  protected readonly atLimitWords = AT_LIMIT;

  /** The editor's form for the notes, which the boxes are bound to. */
  readonly array = input.required<NotesForm>();
  /** The notes as the form holds them now, so the card follows every change. */
  readonly notes = input.required<readonly string[]>();
  readonly locked = input(false);
  /** The editor's errors, by where they are shown (`notes.2` is the third box's). */
  readonly slots = input<Readonly<Record<string, string>>>({});
  /**
   * The recipe being edited (the editor's autosave for it). An Undo belongs to the recipe its note was removed from: when
   * this changes, the offer is taken down, so a note is never put back into another recipe.
   */
  readonly scope = input<object | null>(null);

  protected readonly atLimit = computed(() => this.notes().length >= NOTE_LIMITS.count);
  protected readonly listError = computed(() => this.slots()['notes']);
  protected readonly describedBy = computed(() =>
    this.listError() ? `${this.id}-hint ${this.id}-error` : `${this.id}-hint`,
  );

  constructor() {
    effect(() => {
      this.scope();
      untracked(() => this.takeDownUndo());
    });
    inject(DestroyRef).onDestroy(() => this.takeDownUndo());
  }

  protected boxId(index: number): string {
    return `${this.id}-note-${index}`;
  }

  protected buttonId(direction: 'up' | 'down', index: number): string {
    return `${this.id}-${direction}-${index}`;
  }

  protected messageId(index: number): string {
    return `${this.id}-message-${index}`;
  }

  protected error(index: number): string | undefined {
    return this.slots()[`notes.${index}`];
  }

  protected add(): void {
    if (this.atLimit()) {
      this.toaster.announce(AT_LIMIT);
      return;
    }
    const array = this.array();
    array.push(new FormControl('', { nonNullable: true }));
    this.focusLater(this.boxId(array.length - 1));
  }

  protected keydown(event: KeyboardEvent, index: number): void {
    if (
      this.locked() ||
      event.isComposing ||
      !event.altKey ||
      event.ctrlKey ||
      event.metaKey ||
      (event.key !== 'ArrowUp' && event.key !== 'ArrowDown')
    ) {
      return;
    }
    event.preventDefault();
    this.move(index, event.key === 'ArrowUp' ? 'up' : 'down', 'box');
  }

  protected move(index: number, direction: 'up' | 'down', from: 'box' | 'button'): void {
    const array = this.array();
    const to = direction === 'up' ? index - 1 : index + 1;
    if (to < 0 || to >= array.length) {
      // The keys work at either end too; they say why nothing moved. A button there is disabled.
      this.toaster.announce(direction === 'up' ? 'Already first.' : 'Already last.');
      return;
    }
    const control = array.at(index);
    array.removeAt(index, { emitEvent: false });
    array.insert(to, control);
    this.toaster.announce(`Moved. Now note ${to + 1} of ${array.length}.`);
    if (from === 'box') {
      this.focusNow(this.boxId(to));
      return;
    }
    // The same button again, unless the move took the note to the end it points at (PP4.14's rule).
    const atEnd = direction === 'up' ? to === 0 : to === array.length - 1;
    this.focusNow(this.buttonId(atEnd ? (direction === 'up' ? 'down' : 'up') : direction, to));
  }

  protected remove(index: number): void {
    const array = this.array();
    const text = array.at(index).value;
    array.removeAt(index);
    const next = index < array.length ? index : index - 1;
    this.focusLater(next < 0 ? `${this.id}-add` : this.boxId(next));
    if (text.trim() === '') {
      this.toaster.announce(`Note ${index + 1} removed.`);
      return;
    }
    this.offerUndo(`Note ${index + 1} removed.`, index, text, this.scope());
  }

  private offerUndo(message: string, index: number, text: string, scope: object | null): void {
    this.takeDownUndo();
    this.undoToast = this.toaster.show({
      message,
      tone: 'info',
      action: {
        label: 'Undo',
        run: () => {
          this.undoToast = null;
          // Only into the recipe it came from, and only while it can still be changed.
          if (this.scope() !== scope || this.locked()) {
            return;
          }
          const now = this.array();
          if (now.length >= NOTE_LIMITS.count) {
            // No room: the offer stays, so the note is not lost while room is made.
            this.offerUndo(`${AT_LIMIT} Remove one, then press Undo.`, index, text, scope);
            return;
          }
          const at = Math.min(index, now.length);
          now.insert(at, new FormControl(text, { nonNullable: true }));
          this.focusLater(this.boxId(at));
        },
      },
    });
  }

  private takeDownUndo(): void {
    if (this.undoToast !== null) {
      this.toaster.dismiss(this.undoToast);
      this.undoToast = null;
    }
  }

  private focusNow(id: string): void {
    this.app.tick();
    this.document.getElementById(id)?.focus();
  }

  private focusLater(id: string): void {
    afterNextRender(
      { write: () => this.document.getElementById(id)?.focus() },
      { injector: this.injector },
    );
  }
}
