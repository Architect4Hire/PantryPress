import {
  booleanAttribute,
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
import { RecipeAmounts } from './recipe-amounts';
import { RecipeControls } from './recipe-controls';
import { cardId } from './recipe-anchors';
import {
  BY,
  DISCLAIMER_CLAIM,
  DISCLAIMER_LABELS,
  DISCLAIMER_NUTRITION,
  FILING_LABELS,
  NUTRIENT_NAMES,
  PART_HEADINGS,
  PRINT,
  SERVING_SIZE,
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
 * On a print page (`forPrint`, PP7.9) the card is the whole page: nothing hydrates, there is no link to the page the
 * reader is already on and no place for a rating, and the size page data names is the size that prints.
 *
 * Rendered inside `@defer (hydrate never)` (the page's), so none of this reaches the browser and the card leaves what the
 * resolver hands over. The classic card's look and circle steps alone (the Market preset); the magazine and index styles,
 * the other step styles, badges, the chef note, and the blogger's jump label are PP11.11's. Styled only by `recipe.css`.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [PprButton, PprImage, RecipeAmounts, RecipeControls],
  selector: 'pps-recipe-card',
  template: `
    @defer (hydrate never) {
      <div class="pps-recipe__head">
        <div class="pps-recipe__intro">
          <!--
            On a post the recipe's name is a heading inside the page, under the post's own; on its print page the card is
            the page, so the same name is that page's one top-level heading, and its parts step up with it.
          -->
          @if (forPrint()) {
            <h1 class="pps-recipe__title" [attr.id]="partId('title')">{{ card().title }}</h1>
          } @else {
            <h2 class="pps-recipe__title" [attr.id]="partId('title')">{{ card().title }}</h2>
          }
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
          @if (!forPrint()) {
            <div class="pps-slot" data-slot="recipe-rating"></div>
            @if (printHref(); as printHref) {
              <p class="pps-recipe__actions">
                <a pprButton [href]="printHref" [attr.lang]="wordsLanguage()">{{ print }}</a>
              </p>
            }
          }
        </div>
        @if (card().image; as image) {
          <!-- On a print page the card's photo is the only one, and the page's largest paint, so it is asked for first. -->
          <ppr-image
            class="pps-recipe__photo"
            [image]="image"
            [sizes]="imageSizes"
            [priority]="forPrint()"
          />
        }
      </div>
    }
    @if (forPrint()) {
      @defer (hydrate never) {
        <pps-recipe-amounts
          [card]="card()"
          [variant]="shown()"
          [anchor]="anchor()"
          [locale]="locale()"
          forPrint
        />
      }
    } @else {
      @defer (on idle; hydrate on interaction) {
        <pps-recipe-controls [card]="card()" [anchor]="anchor()" [locale]="locale()" />
      }
    }
    @defer (hydrate never) {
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
                <ul role="list" class="pps-recipe__lines">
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
                <ul role="list" class="pps-recipe__lines">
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
    }
  `,
})
export class RecipeCardView {
  readonly card = input.required<RecipeCard>();
  /** The card's anchor (`recipe-1`), under which its parts name their headings; none, and they take no id. */
  readonly anchor = input.required<string | null>();
  readonly locale = input.required<string>();
  /**
   * Whether this is the recipe's print page (PP7.9, RND-008), where the card is the page: it carries no print link to
   * itself and no place for a rating, and it shows the size page data names rather than controls to change it, since
   * only a post's island can hold a reader's choice and a page may not render differently for a query string (ARCH-005).
   */
  readonly forPrint = input(false, { transform: booleanAttribute });

  protected readonly by = BY;
  protected readonly print = PRINT;
  protected readonly servingSize = SERVING_SIZE;
  protected readonly imageSizes = CARD_IMAGE_SIZES;
  protected readonly partHeadings = PART_HEADINGS;
  protected readonly nutrientNames = NUTRIENT_NAMES;

  protected readonly wordsLanguage = computed(() => fixedWordsLanguage(this.locale()));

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

  /** The size the print page shows: the one page data names (its controls are a post's, PP7.8). */
  protected readonly shown = computed<CardVariant | undefined>(
    () => this.card().variants[this.card().defaultVariant],
  );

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
