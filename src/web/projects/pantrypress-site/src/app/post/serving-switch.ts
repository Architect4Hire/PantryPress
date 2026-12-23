import { ChangeDetectionStrategy, Component, computed, input, linkedSignal } from '@angular/core';
import { CardVariant } from '../page-data/generated/page-data';

/**
 * The spike's island (PP7.2), the shape of PP7.8's: it switches between sizes precomputed in page data (RND-003) and does
 * no arithmetic. Without JavaScript the starting size shows and the page is complete. Since PP7.6 it sits in its recipe
 * card's slot, under the card's heading, and takes its id under the card's anchor (`recipe-1-servings`), the family no
 * heading of a post's body can take (BodyAnchors). PP7.8 rebuilds it on the reader primitives.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'pps-serving-switch',
  template: `
    <section [attr.aria-labelledby]="headingId()">
      <h3 [attr.id]="headingId()">Servings</h3>
      <div role="group" aria-label="Amount">
        @for (variant of variants(); track variant.factor.value; let index = $index) {
          <button
            type="button"
            [attr.aria-pressed]="index === selected()"
            (click)="selected.set(index)"
          >
            {{ variant.factor.text }}
          </button>
        }
      </div>
      @if (current(); as current) {
        <ul>
          @if (current.yield; as yield) {
            <li>{{ yield.text }}</li>
          }
          @for (group of current.ingredientGroups; track $index) {
            @for (line of group.lines; track $index) {
              <li>{{ line.text }}</li>
            }
          }
        </ul>
      }
    </section>
  `,
})
export class ServingSwitch {
  /** The card's anchor (`recipe-1`), under which the switch names its heading; none, and the heading takes no id. */
  readonly anchor = input.required<string | null>();
  readonly variants = input.required<readonly CardVariant[]>();
  /** The size shown first, an index into the variants. */
  readonly start = input(0);
  protected readonly headingId = computed(() => {
    const anchor = this.anchor();
    return anchor === null ? null : `${anchor}-servings`;
  });
  protected readonly selected = linkedSignal(() => this.start());
  protected readonly current = computed<CardVariant | undefined>(
    () => this.variants()[this.selected()],
  );
}
