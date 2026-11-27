import {
  ChangeDetectionStrategy,
  Component,
  effect,
  input,
  model,
  output,
  signal,
  untracked,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { PpButton, PpDialog, PpField, PpTextField } from '@pantrypress/ui';
import type { SelectedBlock } from './block-editor-handle';
import { readVideo, VIDEO_PROBLEMS, videoAddress } from './block-videos';

let nextVideoForm = 0;

/**
 * Adding or changing a video (PP5.9): the address of a video on YouTube or Vimeo, pasted as it is, read as the host and
 * the id a post stores - never the address itself, and never embed code. Any other host is refused in plain words.
 */
@Component({
  selector: 'ppa-video-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, PpButton, PpDialog, PpField, PpTextField],
  template: `
    <pp-dialog [(open)]="open" [heading]="current() ? 'Edit video' : 'Add a video'">
      <form [id]="formId" (submit)="submit($event)" novalidate>
        <pp-field
          label="Video address"
          hint="Copy it from the video's page on YouTube or Vimeo."
          [error]="error() ?? undefined"
        >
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
        @if (current()) {
          <button pp-button variant="quiet" (click)="removeVideo()">Remove video</button>
        }
        <button pp-button (click)="open.set(false)">Cancel</button>
        <button pp-button variant="primary" type="submit" [attr.form]="formId">
          {{ current() ? 'Save' : 'Add video' }}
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
export class VideoDialog {
  readonly open = model(false);
  /** The video being changed; null to add one. */
  readonly current = input<SelectedBlock | null>(null);

  readonly done = output<SelectedBlock>();
  readonly remove = output<void>();

  protected readonly formId = `ppa-video-form-${++nextVideoForm}`;
  protected readonly address = new FormControl('', { nonNullable: true });
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      if (this.open()) {
        const current = untracked(this.current);
        this.address.setValue(current?.type === 'video' ? videoAddress(current) : '');
        this.error.set(null);
      }
    });
  }

  protected submit(event: Event): void {
    event.preventDefault();
    const reading = readVideo(this.address.value);
    if (!reading.ok) {
      this.error.set(VIDEO_PROBLEMS[reading.problem]);
      return;
    }
    this.open.set(false);
    this.done.emit({ type: 'video', ...reading.video });
  }

  protected removeVideo(): void {
    this.open.set(false);
    this.remove.emit();
  }
}
