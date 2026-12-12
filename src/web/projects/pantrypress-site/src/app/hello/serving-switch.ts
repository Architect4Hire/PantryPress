import { ChangeDetectionStrategy, Component, computed, input, linkedSignal } from '@angular/core';
import { CardVariant } from '../page-data/generated/page-data';

/**
 * The spike's island (PP7.2), the shape of PP7.8's: it switches between sizes precomputed in page data (RND-003) and does
 * no arithmetic. Without JavaScript the starting size shows and the page is complete.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'pps-serving-switch',
  template: `
    <section aria-labelledby="pps-servings-heading">
      <h2 id="pps-servings-heading">Servings</h2>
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
  readonly variants = input.required<readonly CardVariant[]>();
  /** The size shown first, an index into the variants. */
  readonly start = input(0);
  protected readonly selected = linkedSignal(() => this.start());
  protected readonly current = computed<CardVariant | undefined>(
    () => this.variants()[this.selected()],
  );
}
