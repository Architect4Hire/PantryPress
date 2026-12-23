import {
  booleanAttribute,
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { RecipeCard } from '../page-data/generated/page-data';
import { cardId, isCardAnchor } from './recipe-anchors';
import { RecipeCardView } from './recipe-card';

/**
 * Where a recipe card goes in a post's body (PP7.6): a section with the card's anchor (`recipe-1`), which "Jump to recipe"
 * and every other link to the card land on, holding the card itself, whose own heading names it (PP7.7) - and the same
 * box on the recipe's print page, where the card is the page (PP7.9). The whole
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
      <pps-recipe-card
        [card]="card()"
        [anchor]="anchor()"
        [locale]="locale()"
        [forPrint]="forPrint()"
      />
    </section>
  `,
})
export class RecipeSlot {
  readonly card = input.required<RecipeCard>();
  readonly locale = input.required<string>();
  /** Whether this is the recipe's own print page (PP7.9), where the card is the page; passed to the card. */
  readonly forPrint = input(false, { transform: booleanAttribute });

  /** The card's anchor, when it has an anchor's form; else the section takes no id (nothing can jump to it). */
  protected readonly anchor = computed(() =>
    isCardAnchor(this.card().anchor) ? this.card().anchor : null,
  );
  /** The card's own heading, which the card writes inside its head; the section is named by it. */
  protected readonly titleId = computed(() => cardId(this.anchor(), 'title'));
}
