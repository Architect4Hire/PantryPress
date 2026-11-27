import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  input,
  model,
  output,
  signal,
  untracked,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { PpButton, PpDialog, PpField, PpTextField } from '@pantrypress/ui';
import { LINK_PROBLEMS, readLink } from './block-links';

let nextLinkForm = 0;

/**
 * Adding or changing a link (PP5.7): one box for the address, read by `readLink` before anything is set, so only an
 * address the server accepts ever reaches the post. With nothing selected the address becomes the link's words, and
 * the hint says so. Opened from the toolbar's Link button or Mod+K; Escape or Cancel changes nothing.
 */
@Component({
  selector: 'ppa-link-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, PpButton, PpDialog, PpField, PpTextField],
  template: `
    <pp-dialog [(open)]="open" [heading]="href() ? 'Change link' : 'Add a link'">
      <form [id]="formId" (submit)="submit($event)" novalidate>
        <pp-field label="Link to" [hint]="hint()" [error]="error() ?? undefined">
          <input
            pp-text-field
            type="text"
            inputmode="url"
            autocomplete="off"
            autocapitalize="off"
            spellcheck="false"
            [formControl]="address"
            ppInitialFocus
          />
        </pp-field>
      </form>
      <div ppDialogActions class="actions">
        @if (href()) {
          <button pp-button variant="quiet" (click)="removeLink()">Remove link</button>
        }
        <button pp-button (click)="open.set(false)">Cancel</button>
        <button pp-button variant="primary" type="submit" [attr.form]="formId">
          {{ href() ? 'Save link' : 'Add link' }}
        </button>
      </div>
    </pp-dialog>
  `,
  styles: `
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
      justify-content: flex-end;
    }
  `,
})
export class LinkDialog {
  readonly open = model(false);
  /** The address of the link being changed, or null for a new one. */
  readonly href = input<string | null>(null);
  /** Whether words are selected for the link to go on. */
  readonly hasSelection = input(false);

  readonly save = output<string>();
  readonly remove = output<void>();

  protected readonly formId = `ppa-link-form-${++nextLinkForm}`;
  protected readonly address = new FormControl('', { nonNullable: true });
  protected readonly error = signal<string | null>(null);
  protected readonly hint = computed(() =>
    this.href() || this.hasSelection()
      ? 'A web address or an email address.'
      : 'A web address or an email address. Nothing is selected, so the address is added as the words.',
  );

  constructor() {
    // Each opening starts from the link as it is.
    effect(() => {
      if (this.open()) {
        const href = untracked(this.href);
        this.address.setValue(href ? href.replace(/^mailto:/, '') : '');
        this.error.set(null);
      }
    });
  }

  protected submit(event: Event): void {
    event.preventDefault();
    const reading = readLink(this.address.value);
    if (!reading.ok) {
      this.error.set(LINK_PROBLEMS[reading.problem]);
      return;
    }
    this.open.set(false);
    this.save.emit(reading.href);
  }

  protected removeLink(): void {
    this.open.set(false);
    this.remove.emit();
  }
}
