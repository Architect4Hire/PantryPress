import {
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { PprButton, PprImage } from '@pantrypress/ui/themes';
import { CardVariant, RecipeCard } from '../page-data/generated/page-data';
import { isSitePath } from '../shell/menu-links';
import { fixedWordsLanguage } from '../shell/site-attributes';
import { cardId } from './recipe-slot';
import {
  BY,
  DISCLAIMER_CLAIM,
  DISCLAIMER_LABELS,
  DISCLAIMER_NUTRITION,
  FILING_LABELS,
  MAKES,
  NUTRIENT_NAMES,
  PART_HEADINGS,
  PRINT,
  ROUNDED,
  SERVING_SIZE,
  TIME_LABELS,
  UNSCALED_WORDS,
  VariantChange,
} from './recipe-words';

/**
 * How wide the card's photo is shown, for the browser to choose a file before the layout is known: the 200px column
 * beside the recipe's words in the card's head, or the 220px thumbnail it becomes under the words in a narrow container
 * (`recipe.css`, the mockup's card head). Far narrower than the featured image's (`FEATURED_IMAGE_SIZES`), which spans
 * the whole text column: the card shows the post's own featured image again (PP6.1b), so showing it full width would
 * send the reader the same large photo twice and push the recipe itself off the screen.
 */
export const CARD_IMAGE_SIZES = '(min-width: 35rem) 200px, 220px';

/**
 * A recipe as its card shows it (PP7.7, RND-003, RND-004, RCP-001 to RCP-006): the one size and unit system page data
 * names as the card's default (`defaultVariant`, 1× as written until PP11 adds a unit-system setting), with the steps of
 * that variant's own unit system beside it. The page does no arithmetic of any kind: every size and unit system was made
 * when page data was built, and this card only shows one of them. PP7.8's island switches between them.
 *
 * Everything here is the blogger's or page data's. The card's own English words - what each part, time, and nutrient is
 * called, the flags, the disclaimer - are `recipe-words.ts`, marked `lang="en"` on a site in another language (PP11.8).
 *
 * - **Nothing is invented (RCP-006, RND-004, CMP-005).** The nutrition panel shows only the nutrients the blogger
 *   entered, exactly as entered, and only when any was; the course, cuisine, diet, and allergen words are only those
 *   chosen. Whenever the card shows any of the three it shows the disclaimer: the figures are the blogger's own, and
 *   nothing on the card is a nutrition or allergen claim.
 * - **A line that did not change says so.** `unscaled` tells the reader a line is as written where the variant would
 *   otherwise have changed it - but at 1× as written nothing was going to change, so the flag is left off there.
 * - **The photo is the post's featured image (PP6.1b)**, already the page's largest paint above the body, so here it is
 *   lazy.
 * - The rating and the rate control are an empty place until PP12; the print page is PP7.9's (the link is the card's,
 *   spec 12). The recipe's video is not shown yet: building its embed address belongs with the one builder of frames
 *   (`VideoEmbeds`, rendering.md), so it is a hand-off, not a second copy here.
 *
 * Rendered inside `@defer (hydrate never)` (the page's), so none of this reaches the browser and the card leaves what the
 * resolver hands over. The classic card's look and circle steps alone (the Market preset); the magazine and index styles,
 * the other step styles, badges, the chef note, and the blogger's jump label are PP11.11's. Styled only by `recipe.css`.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [PprButton, PprImage],
  selector: 'pps-recipe-card',
  template: `
    <div class="pps-recipe__head">
      <div class="pps-recipe__intro">
        <h2 class="pps-recipe__title" [attr.id]="partId('title')">{{ card().title }}</h2>
        @if (card().summary; as summary) {
          <p class="pps-recipe__summary">{{ summary }}</p>
        }
        <!-- &ngsp; keeps the one space between a word and what follows it, which a line break here would not. -->
        @if (card().author; as author) {
          <p class="pps-recipe__by">
            <span [attr.lang]="wordsLanguage()">{{ by }}</span
            >&ngsp;{{ author }}
          </p>
        }
        <div class="pps-slot" data-slot="recipe-rating"></div>
        @if (printHref(); as printHref) {
          <p class="pps-recipe__actions">
            <a pprButton [href]="printHref" [attr.lang]="wordsLanguage()">{{ print }}</a>
          </p>
        }
      </div>
      @if (card().image; as image) {
        <ppr-image class="pps-recipe__photo" [image]="image" [sizes]="imageSizes" />
      }
    </div>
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
        @if (shown()?.yield; as made) {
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
    <div class="pps-recipe__body">
      @if (lineGroups().length > 0) {
        <div class="pps-recipe__column">
          <h3
            class="pps-recipe__part"
            [attr.id]="partId('ingredients')"
            [attr.lang]="wordsLanguage()"
          >
            {{ partHeadings.ingredients }}
          </h3>
          @for (group of lineGroups(); track $index) {
            @if (group.heading; as heading) {
              <h4 class="pps-recipe__group">{{ heading }}</h4>
            }
            <ul class="pps-recipe__lines" role="list">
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
          <h3 class="pps-recipe__part" [attr.id]="partId('steps')" [attr.lang]="wordsLanguage()">
            {{ partHeadings.steps }}
          </h3>
          @for (group of stepGroups(); track $index) {
            @if (group.heading; as heading) {
              <h4 class="pps-recipe__group">{{ heading }}</h4>
            }
            <ol class="pps-recipe__steps" role="list">
              @for (step of group.steps; track $index) {
                <li>{{ step.text }}</li>
              }
            </ol>
          }
        </div>
      }
    </div>
    @if (card().equipment.length > 0 || card().notes.length > 0 || nutrition() !== null) {
      <div class="pps-recipe__foot">
        @if (card().equipment.length > 0 || card().notes.length > 0) {
          <div class="pps-recipe__column">
            @if (card().equipment.length > 0) {
              <h3
                class="pps-recipe__part pps-recipe__part--minor"
                [attr.id]="partId('equipment')"
                [attr.lang]="wordsLanguage()"
              >
                {{ partHeadings.equipment }}
              </h3>
              <ul class="pps-recipe__lines" role="list">
                @for (item of card().equipment; track $index) {
                  <li>{{ item }}</li>
                }
              </ul>
            }
            @if (card().notes.length > 0) {
              <h3
                class="pps-recipe__part pps-recipe__part--minor"
                [attr.id]="partId('notes')"
                [attr.lang]="wordsLanguage()"
              >
                {{ partHeadings.notes }}
              </h3>
              <ul class="pps-recipe__lines" role="list">
                @for (note of card().notes; track $index) {
                  <li>{{ note }}</li>
                }
              </ul>
            }
          </div>
        }
        @if (nutrition(); as nutrition) {
          <div class="pps-recipe__column">
            <h3
              class="pps-recipe__part pps-recipe__part--minor"
              [attr.id]="partId('nutrition')"
              [attr.lang]="wordsLanguage()"
            >
              {{ partHeadings.nutrition }}
            </h3>
            <dl class="pps-recipe__nutrition">
              @if (nutrition.servingSize; as size) {
                <div class="pps-recipe__nutrient">
                  <dt [attr.lang]="wordsLanguage()">{{ servingSize }}</dt>
                  <dd>{{ size }}</dd>
                </div>
              }
              @for (fact of nutrition.facts; track fact.nutrient) {
                <div class="pps-recipe__nutrient">
                  <dt [attr.lang]="wordsLanguage()">{{ nutrientNames[fact.nutrient] }}</dt>
                  <dd>{{ fact.amount }}&ngsp;{{ fact.unit }}</dd>
                </div>
              }
            </dl>
          </div>
        }
      </div>
    }
    @if (filing().length > 0) {
      <dl class="pps-recipe__meta">
        @for (entry of filing(); track entry.label) {
          <div class="pps-recipe__filed">
            <dt [attr.lang]="wordsLanguage()">{{ entry.label }}</dt>
            <dd [attr.lang]="wordsLanguage()">{{ entry.words }}</dd>
          </div>
        }
      </dl>
    }
    @if (disclaimer(); as disclaimer) {
      <p class="pps-recipe__disclaimer" [attr.lang]="wordsLanguage()">{{ disclaimer }}</p>
    }
  `,
})
export class RecipeCardView {
  readonly card = input.required<RecipeCard>();
  /** The card's anchor (`recipe-1`), under which its parts name their headings; none, and they take no id. */
  readonly anchor = input.required<string | null>();
  readonly locale = input.required<string>();

  protected readonly by = BY;
  protected readonly print = PRINT;
  protected readonly makes = MAKES;
  protected readonly rounded = ROUNDED;
  protected readonly servingSize = SERVING_SIZE;
  protected readonly imageSizes = CARD_IMAGE_SIZES;
  protected readonly partHeadings = PART_HEADINGS;
  protected readonly timeLabels = TIME_LABELS;
  protected readonly nutrientNames = NUTRIENT_NAMES;

  protected readonly wordsLanguage = computed(() => fixedWordsLanguage(this.locale()));

  /** The one variant this card shows: page data's default. A document naming none shows no amounts at all. */
  protected readonly shown = computed<CardVariant | undefined>(
    () => this.card().variants[this.card().defaultVariant],
  );

  /**
   * The steps of the shown variant's own unit system: steps never scale, only their temperatures convert. Page data is
   * meant to carry a set for every unit system a variant uses, but nothing on this tier can check that, so a card whose
   * set is missing falls back to the blogger's own words rather than show a recipe with no method at all. A temperature
   * then reads in the system the blogger wrote it in, which is what a reader would rather have than nothing.
   */
  protected readonly stepGroups = computed(() => {
    const shown = this.shown();
    if (shown === undefined) {
      return [];
    }
    const steps = this.card().steps;
    const set =
      steps.find((one) => one.units === shown.units) ??
      steps.find((one) => one.units === 'as-written');
    return (set?.groups ?? []).filter((group) => group.steps.length > 0);
  });

  /**
   * The ingredient groups the card shows, each line with the one thing the card says about its amount, if anything: that
   * it was rounded, or - only where the shown variant would otherwise have changed it - why it is as written. A line is
   * never both, since a line nothing changed was never rounded. Joined into one word here, so the line and what it says
   * are always one space apart however the template is formatted.
   */
  protected readonly lineGroups = computed(() => {
    const change = this.change();
    return (this.shown()?.ingredientGroups ?? [])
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

  /** Whether the times row has anything in it; with no time and no yield there is no row. */
  protected readonly hasFacts = computed(() => {
    const { prep, cook, additional, total } = this.card().times;
    return (
      prep !== null ||
      cook !== null ||
      additional !== null ||
      total !== null ||
      (this.shown()?.yield ?? null) !== null
    );
  });

  /**
   * What the shown variant would have done to its lines, and so what a line it could not change is told to say: a size
   * other than 1× scales their amounts, and a unit system other than the blogger's writes them again in the other one.
   * None, and nothing was going to change, so a line that is as written says nothing at all.
   */
  protected readonly change = computed<VariantChange | null>(() => {
    const shown = this.shown();
    if (shown === undefined) {
      return null;
    }
    if (shown.factor.value !== '1') {
      return 'scaled';
    }
    return shown.units === 'as-written' ? null : 'converted';
  });

  /** What the recipe is filed under, each kind only when the blogger chose any of its words (RND-004). */
  protected readonly filing = computed(() => {
    const card = this.card();
    return (
      [
        ['courses', card.courses],
        ['cuisines', card.cuisines],
        ['diets', card.diets],
        ['allergens', card.allergens],
      ] as const
    )
      .filter(([, words]) => words.length > 0)
      .map(([kind, words]) => ({ label: FILING_LABELS[kind], words: words.join(', ') }));
  });

  /** The nutrition panel, only when a value was entered: a serving size with no values is no panel (RCP-006). */
  protected readonly nutrition = computed(() => {
    const nutrition = this.card().nutrition;
    return nutrition !== null && nutrition.facts.length > 0 ? nutrition : null;
  });

  /**
   * The disclaimer, shown whenever the card shows nutrition, a diet, or an allergen - never one of the three without it
   * (RCP-006, RND-004, CMP-005). Its middle sentence is there only when a dietary or allergen label is.
   */
  protected readonly disclaimer = computed(() => {
    const card = this.card();
    const labels = card.diets.length > 0 || card.allergens.length > 0;
    const facts = this.nutrition() !== null;
    if (!labels && !facts) {
      return null;
    }
    return [
      facts ? DISCLAIMER_NUTRITION : null,
      labels ? DISCLAIMER_LABELS : null,
      DISCLAIMER_CLAIM,
    ]
      .filter((sentence) => sentence !== null)
      .join(' ');
  });

  /**
   * The recipe's print page (RND-008, PP7.9), only when page data names a path on this site. A card's print address is
   * always the site's own page, so anything else - another host, `data:`, `javascript:` - is a builder's mistake, and
   * the card shows no print link rather than lead a reader off the blog from inside the recipe (`isSitePath`, as the
   * frame checks a menu's links).
   */
  protected readonly printHref = computed(() => {
    const href = this.card().printHref;
    return isSitePath(href) ? href : null;
  });

  /** A part's heading id under the card's anchor (`recipe-1-ingredients`); with no anchor, no id. */
  protected partId(part: keyof typeof PART_HEADINGS | 'title'): string | null {
    return cardId(this.anchor(), part);
  }
}
