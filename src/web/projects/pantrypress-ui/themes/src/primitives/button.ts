import { Directive, ElementRef, inject, input } from '@angular/core';

export type PprButtonVariant = 'primary' | 'secondary';

/**
 * A reader's button (PP7.4a), on the browser's own `<button>` or `<a>`: `<button pprButton variant="primary"
 * type="submit">Subscribe</button>`, `<a pprButton href="/recipes">All recipes</a>`. Secondary unless chosen: one
 * primary per step. A `<button>` is `type="button"` unless it says otherwise, so none submits a form by accident; a form
 * that must work without JavaScript says `type="submit"`. `aria-pressed="true"` looks pressed (PP7.8's amounts).
 * Styled by reader.css alone; it listens to nothing, so it never needs hydrating.
 */
@Directive({
  selector: 'button[pprButton], a[pprButton]',
  host: {
    class: 'ppr-button',
    '[attr.data-variant]': 'variant()',
    '[attr.type]': 'isButton ? type() : null',
  },
})
export class PprButton {
  protected readonly isButton =
    inject<ElementRef<HTMLElement>>(ElementRef).nativeElement.tagName.toLowerCase() === 'button';

  readonly variant = input<PprButtonVariant>('secondary');
  readonly type = input<'button' | 'submit' | 'reset'>('button');
}
