import {
  booleanAttribute,
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { CardVariant, RecipeCard } from '../page-data/generated/page-data';
import { fixedWordsLanguage } from '../shell/site-attributes';
import { cardId } from './recipe-anchors';
import {
  MAKES,
  PART_HEADINGS,
  ROUNDED,
  TIME_LABELS,
  UNSCALED_WORDS,
  VariantChange,
} from './recipe-words';

/**
 * Everything a recipe's size and unit system decide: its times, where only the yield changes with the size, and the
 * ingredients beside the method. Shown by whatever holds the variant - the card's controls on a post (PP7.8), the card
 * itself on a print page (PP7.9) - so one piece renders a variant however a reader arrives at it, and the words about an
 * amount are never written twice. Whatever a page puts between the two (the controls, on a post) is projected.
 *
 * One component rather than two, deliberately: each one Angular compiles costs the page's budget about 1.5 KB gzip
 * (measured at PP7.9), and the recipe's page had no room for a second (RND-007).
 *
 * **Nothing is worked out here.** Every size and unit system was made when page data was built (RND-003); this shows the
 * one it is given. A line the variant could not change says so, and says it in the words of what that variant would have
 * done: a size scales amounts, a unit system writes them again in the other one.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  selector: 'pps-recipe-amounts',
  template: `
    @if (hasFacts()) {
      <dl class="pps-recipe__times">
        @if (card().times.prep; as prep) {
          <div class="pps-recipe__fact">
            <dt [attr.lang]="wordsLanguage()">{{ timeLabels.prep }}</dt>
            <dd>
              <time [attr.datetime]="prep.iso">{{ prep.text }}</time>
            </dd>
          </div>
        }
        @if (card().times.cook; as cook) {
          <div class="pps-recipe__fact">
            <dt [attr.lang]="wordsLanguage()">{{ timeLabels.cook }}</dt>
            <dd>
              <time [attr.datetime]="cook.iso">{{ cook.text }}</time>
            </dd>
          </div>
        }
        @if (card().times.additional; as additional) {
          <div class="pps-recipe__fact">
            <dt>{{ additional.label }}</dt>
            <dd>
              <time [attr.datetime]="additional.duration.iso">{{ additional.duration.text }}</time>
            </dd>
          </div>
        }
        @if (card().times.total; as total) {
          <div class="pps-recipe__fact">
            <dt [attr.lang]="wordsLanguage()">{{ timeLabels.total }}</dt>
            <dd>
              <time [attr.datetime]="total.iso">{{ total.text }}</time>
            </dd>
          </div>
        }
        @if (variant()?.yield; as made) {
          <div class="pps-recipe__fact">
            <dt [attr.lang]="wordsLanguage()">{{ makes }}</dt>
            <dd>
              {{ made.text }}
              @if (made.isRounded) {
                <span class="pps-recipe__flag" [attr.lang]="wordsLanguage()">{{ rounded }}</span>
              }
            </dd>
          </div>
        }
      </dl>
    }
    <ng-content />
    <div class="pps-recipe__body">
      @if (lineGroups().length > 0) {
        <div class="pps-recipe__column">
          @if (forPrint()) {
            <h2
              class="pps-recipe__part"
              [attr.id]="partId('ingredients')"
              [attr.lang]="wordsLanguage()"
            >
              {{ partHeadings.ingredients }}
            </h2>
          } @else {
            <h3
              class="pps-recipe__part"
              [attr.id]="partId('ingredients')"
              [attr.lang]="wordsLanguage()"
            >
              {{ partHeadings.ingredients }}
            </h3>
          }
          @for (group of lineGroups(); track $index) {
            @if (group.heading; as heading) {
              <h4 class="pps-recipe__group">{{ heading }}</h4>
            }
            <ul role="list" class="pps-recipe__lines">
              @for (line of group.lines; track $index) {
                <li>
                  {{ line.text }}
                  @if (line.flag; as flag) {
                    <span class="pps-recipe__flag" [attr.lang]="wordsLanguage()">{{ flag }}</span>
                  }
                </li>
              }
            </ul>
          }
        </div>
      }
      @if (stepGroups().length > 0) {
        <div class="pps-recipe__column">
          @if (forPrint()) {
            <h2 class="pps-recipe__part" [attr.id]="partId('steps')" [attr.lang]="wordsLanguage()">
              {{ partHeadings.steps }}
            </h2>
          } @else {
            <h3 class="pps-recipe__part" [attr.id]="partId('steps')" [attr.lang]="wordsLanguage()">
              {{ partHeadings.steps }}
            </h3>
          }
          @for (group of stepGroups(); track $index) {
            @if (group.heading; as heading) {
              <h4 class="pps-recipe__group">{{ heading }}</h4>
            }
            <ol role="list" class="pps-recipe__steps">
              @for (step of group.steps; track $index) {
                <li>{{ step.text }}</li>
              }
            </ol>
          }
        </div>
      }
    </div>
  `,
})
export class RecipeAmounts {
  readonly card = input.required<RecipeCard>();
  /** The size and unit system shown; none, and there is nothing to show. */
  readonly variant = input.required<CardVariant | undefined>();
  /** The card's anchor, under which the parts name their headings; none, and they take no id. */
  readonly anchor = input.required<string | null>();
  readonly locale = input.required<string>();
  /** Whether the card is its own print page, where its headings step up with its title (PP7.9). */
  readonly forPrint = input(false, { transform: booleanAttribute });

  protected readonly makes = MAKES;
  protected readonly rounded = ROUNDED;
  protected readonly timeLabels = TIME_LABELS;
  protected readonly partHeadings = PART_HEADINGS;
  protected readonly wordsLanguage = computed(() => fixedWordsLanguage(this.locale()));

  /** Whether the times row has anything in it; with no time and no yield there is no row. */
  protected readonly hasFacts = computed(() => {
    const { prep, cook, additional, total } = this.card().times;
    return (
      prep !== null ||
      cook !== null ||
      additional !== null ||
      total !== null ||
      (this.variant()?.yield ?? null) !== null
    );
  });

  /**
   * The steps of the shown variant's own unit system: steps never scale, only their temperatures convert. Page data is
   * meant to carry a set for every unit system a variant uses, but nothing on this tier can check that, so a card whose
   * set is missing falls back to the blogger's own words rather than show a recipe with no method at all.
   */
  protected readonly stepGroups = computed(() => {
    const variant = this.variant();
    if (variant === undefined) {
      return [];
    }
    const steps = this.card().steps;
    const set =
      steps.find((one) => one.units === variant.units) ??
      steps.find((one) => one.units === 'as-written');
    return (set?.groups ?? []).filter((group) => group.steps.length > 0);
  });

  /**
   * What the shown variant would have done to its lines, and so what a line it could not change is told to say: a size
   * other than 1× scales their amounts, and a unit system other than the blogger's writes them again in the other one.
   * None, and nothing was going to change, so a line that is as written says nothing at all.
   */
  private readonly change = computed<VariantChange | null>(() => {
    const variant = this.variant();
    if (variant === undefined) {
      return null;
    }
    if (variant.factor.value !== '1') {
      return 'scaled';
    }
    return variant.units === 'as-written' ? null : 'converted';
  });

  /**
   * The ingredient groups shown, each line with the one thing said about its amount, if anything: that it was rounded,
   * or - only where the shown variant would otherwise have changed it - why it is as written. A line is never both,
   * since a line nothing changed was never rounded. Joined into one word here, so the line and what it says are always
   * one space apart however the template is formatted.
   */
  protected readonly lineGroups = computed(() => {
    const change = this.change();
    return (this.variant()?.ingredientGroups ?? [])
      .filter((group) => group.lines.length > 0)
      .map((group) => ({
        heading: group.heading,
        lines: group.lines.map((line) => ({
          text: line.text,
          flag:
            [
              line.isRounded ? ROUNDED : null,
              change !== null && line.unscaled !== null
                ? UNSCALED_WORDS[line.unscaled][change]
                : null,
            ]
              .filter((word) => word !== null)
              .join(' ') || null,
        })),
      }));
  });

  /** A part's heading id under the card's anchor (`recipe-1-ingredients`); with no anchor, no id. */
  protected partId(part: keyof typeof PART_HEADINGS): string | null {
    return cardId(this.anchor(), part);
  }
}
