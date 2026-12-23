import {
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { RecipeCard } from '../page-data/generated/page-data';
import { RecipeCardView } from './recipe-card';

/**
 * Whether an id is a recipe card's anchor - `recipe-1`, `recipe-2`, … - the family BodyAnchors keeps from every heading
 * of a body and from the frame. Page data names the anchor; the page writes it as an id only in that form, so a builder's
 * mistake can never give a card the frame's `main` or a heading's id.
 */
export function isCardAnchor(anchor: string): boolean {
  return /^recipe-[1-9][0-9]*$/.test(anchor);
}

/** A name under a card's anchor (`recipe-1-title`, `recipe-1-ingredients`); with no anchor, no name at all. */
export function cardId(anchor: string | null, part: string): string | null {
  return anchor === null ? null : `${anchor}-${part}`;
}

/**
 * Where a recipe card goes in a post's body (PP7.6): a section with the card's anchor (`recipe-1`), which "Jump to recipe"
 * and every other link to the card land on, holding the card itself, whose own heading names it (PP7.7). The whole
 * slot renders inside the page's `@defer (hydrate never)`: nothing in it listens, so none of its code reaches the
 * browser, and the card leaves what the resolver hands over. PP7.8 adds the one part that wakes - the controls that
 * switch size and unit system, and cook mode - and only when the reader uses it.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [RecipeCardView],
  selector: 'pps-recipe-slot',
  template: `
    <section class="pps-recipe" [attr.id]="anchor()" [attr.aria-labelledby]="titleId()">
      <pps-recipe-card [card]="card()" [anchor]="anchor()" [locale]="locale()" />
    </section>
  `,
})
export class RecipeSlot {
  readonly card = input.required<RecipeCard>();
  readonly locale = input.required<string>();

  /** The card's anchor, when it has an anchor's form; else the section takes no id (nothing can jump to it). */
  protected readonly anchor = computed(() =>
    isCardAnchor(this.card().anchor) ? this.card().anchor : null,
  );
  /** The card's own heading, which the card writes inside its head; the section is named by it. */
  protected readonly titleId = computed(() => cardId(this.anchor(), 'title'));
}
