import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  forwardRef,
  input,
  model,
  viewChild,
} from '@angular/core';
import { NG_VALUE_ACCESSOR } from '@angular/forms';
import { PpChoiceBase } from '../choice/choice-base';
import { nextId } from '../field/field-context';

/**
 * A yes-or-no choice with its own label (PP3.3), on the browser's own checkbox. The label wraps the box, so the words
 * are part of what a pointer can press. Use it in a reactive form (a boolean) or with `[(checked)]`.
 */
@Component({
  selector: 'pp-checkbox',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => PpCheckbox), multi: true },
  ],
  template: `
    <label class="row">
      <input
        #box
        class="box"
        type="checkbox"
        [checked]="checked()"
        [disabled]="isDisabled()"
        [attr.aria-describedby]="describedBy()"
        (change)="toggle($event)"
        (blur)="onTouched()"
      />
      <span class="text">{{ label() }}</span>
    </label>
    @if (hint(); as hint) {
      <p class="hint" [id]="hintId">{{ hint }}</p>
    }
  `,
  styleUrls: ['../choice/choice.css', './checkbox.css'],
})
export class PpCheckbox extends PpChoiceBase<boolean> {
  readonly label = input.required<string>();
  readonly hint = input<string>();
  readonly checked = model(false);
  /* eslint-disable-next-line @angular-eslint/no-input-rename -- the native attribute's name, joined with the hint's */
  readonly callerDescribedBy = input<string | undefined>(undefined, { alias: 'aria-describedby' });

  protected readonly hintId = `${nextId('checkbox')}-hint`;
  /** The hint, then the caller's own description ids (a flag shown beside the box, say). */
  protected readonly describedBy = computed(
    () =>
      [this.hint() ? this.hintId : null, this.callerDescribedBy()]
        .filter((id) => !!id && id.trim() !== '')
        .join(' ') || null,
  );
  private readonly box = viewChild.required<ElementRef<HTMLInputElement>>('box');

  constructor() {
    super();
    // The binding gives a prerendered page its first state; this keeps the element in step after that, including a
    // change undone before the view next refreshed, which a binding alone would miss.
    effect(() => {
      this.box().nativeElement.checked = this.checked();
    });
  }

  writeValue(value: boolean): void {
    this.checked.set(!!value);
  }

  protected toggle(event: Event): void {
    const checked = (event.target as HTMLInputElement).checked;
    this.checked.set(checked);
    this.changed(checked);
  }
}
