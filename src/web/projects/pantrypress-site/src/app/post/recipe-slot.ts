import {
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { RecipeCard } from '../page-data/generated/page-data';
import { ServingSwitch } from './serving-switch';

/**
 * Whether an id is a recipe card's anchor - `recipe-1`, `recipe-2`, … - the family BodyAnchors keeps from every heading
 * of a body and from the frame. Page data names the anchor; the page writes it as an id only in that form, so a builder's
 * mistake can never give a card the frame's `main` or a heading's id.
 */
export function isCardAnchor(anchor: string): boolean {
  return /^recipe-[1-9][0-9]*$/.test(anchor);
}

/**
 * Where a recipe card goes in a post's body (PP7.6): a section with the card's anchor (`recipe-1`), which "Jump to recipe"
 * and every other link to the card land on, headed by the recipe's name. PP7.7 builds the card inside it; until then it
 * holds the spike's servings island (PP7.2), the one part of a post that wakes, and only when the reader uses it. The
 * slot itself hydrates, because the island inside it must; its words are bindings, not code that runs.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [ServingSwitch],
  selector: 'pps-recipe-slot',
  template: `
    <section class="pps-recipe" [attr.id]="anchor()" [attr.aria-labelledby]="titleId()">
      <h2 class="pps-recipe__title" [attr.id]="titleId()">{{ card().title }}</h2>
      @defer (on idle; hydrate on interaction) {
        <pps-serving-switch
          [anchor]="anchor()"
          [variants]="sizes().variants"
          [start]="sizes().start"
        />
      }
    </section>
  `,
})
export class RecipeSlot {
  readonly card = input.required<RecipeCard>();

  /** The card's anchor, when it has an anchor's form; else the section takes no id (nothing can jump to it). */
  protected readonly anchor = computed(() =>
    isCardAnchor(this.card().anchor) ? this.card().anchor : null,
  );
  protected readonly titleId = computed(() => {
    const anchor = this.anchor();
    return anchor === null ? null : `${anchor}-title`;
  });

  /** The card's sizes in the unit system it shows first, and which of them that is (1×: RND-003's no-JS default). */
  protected readonly sizes = computed(() => {
    const card = this.card();
    const first = card.variants[card.defaultVariant];
    if (first === undefined) {
      return { variants: [], start: 0 };
    }
    const variants = card.variants.filter((variant) => variant.units === first.units);
    return { variants, start: Math.max(0, variants.indexOf(first)) };
  });
}
