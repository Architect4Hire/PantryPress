import {
  booleanAttribute,
  ChangeDetectionStrategy,
  Component,
  computed,
  Directive,
  inject,
  input,
  ViewEncapsulation,
} from '@angular/core';

/**
 * A labelled form field for readers (PP7.4a): a comment, a signup, a contact message. It works as a plain form posts,
 * with no JavaScript. Its id is the caller's, so every render writes the same ids (ARCH-005). The words come in reading
 * order: label, hint, then the error, then the control, which names both. An error is said in words and marked by a
 * bar beside the field and a heavier border, never by color alone (no danger color in the token contract, PP7.4).
 * "(required)" is shown, not spoken, since the control's own `required` says it. A form that answers in its own words
 * sets `novalidate`, or the browser's bubbles come first.
 *
 * `<ppr-field fieldId="comment-name" label="Name" required><input pprInput name="name" /></ppr-field>`
 */
@Component({
  selector: 'ppr-field',
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  host: { class: 'ppr-field', '[attr.data-invalid]': 'error() ? "" : null' },
  template: `
    <label class="ppr-field__label" [attr.for]="fieldId()"
      >{{ label() }}
      @if (required()) {
        <span class="ppr-field__required" aria-hidden="true">{{ requiredLabel() }}</span>
      }
    </label>
    @if (hint()) {
      <p class="ppr-field__hint" [attr.id]="hintId()">{{ hint() }}</p>
    }
    @if (error()) {
      <p class="ppr-field__error" [attr.id]="errorId()">{{ error() }}</p>
    }
    <ng-content />
  `,
})
export class PprField {
  readonly fieldId = input.required<string>();
  readonly label = input.required<string>();
  readonly hint = input<string | null>(null);
  readonly error = input<string | null>(null);
  readonly required = input(false, { transform: booleanAttribute });
  readonly requiredLabel = input('(required)');

  // A double hyphen, so no field's hint or error can take another field's id (`email` and `email-error`).
  readonly hintId = computed(() => `${this.fieldId()}--hint`);
  readonly errorId = computed(() => `${this.fieldId()}--error`);
  /** What the control names to be described by: the hint, then the error, as they are shown. */
  readonly describedBy = computed(
    () =>
      [this.hint() ? this.hintId() : null, this.error() ? this.errorId() : null]
        .filter((id) => id !== null)
        .join(' ') || null,
  );
}

/**
 * The control inside a `ppr-field`, on the browser's own text-like `<input>` or `<textarea>`, which takes its ids from
 * it. A checkbox or radio is laid out beside its words, which this field is not, so it is not one.
 */
@Directive({
  selector: 'input[pprInput]:not([type=checkbox]):not([type=radio]), textarea[pprInput]',
  host: {
    class: 'ppr-input',
    '[attr.id]': 'field.fieldId()',
    '[attr.aria-describedby]': 'field.describedBy()',
    '[attr.aria-invalid]': 'field.error() ? "true" : null',
    '[attr.required]': 'field.required() ? "" : null',
  },
})
export class PprInput {
  protected readonly field: PprField;

  constructor() {
    const field = inject(PprField, { optional: true });
    if (field === null) {
      throw new Error('pprInput belongs inside a ppr-field, which gives it its label and ids.');
    }
    this.field = field;
  }
}
