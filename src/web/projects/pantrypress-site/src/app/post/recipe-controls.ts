import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ViewEncapsulation,
  computed,
  inject,
  input,
  signal,
} from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { PprButton } from '@pantrypress/ui/themes';
import { CardUnits, CardVariant, RecipeCard } from '../page-data/generated/page-data';
import { fixedWordsLanguage } from '../shell/site-attributes';
import { cardId } from './recipe-anchors';
import {
  CONTROL_LABELS,
  MAKES,
  NO_SCRIPT_NOTE,
  NO_SCRIPT_NOTE_COOK_ONLY,
  PART_HEADINGS,
  ROUNDED,
  SCREEN_STAYS_ON,
  SIZE_SPOKEN,
  TIME_LABELS,
  UNITS_WORDS,
  UNSCALED_WORDS,
  VariantChange,
} from './recipe-words';

/** One size the card offers, across every unit system: what a reader presses, and which variants answer to it. */
interface SizeOption {
  readonly key: string;
  readonly label: string;
  readonly spoken: string | null;
}

/** One unit system the card offers. */
interface UnitsOption {
  readonly units: CardUnits;
  readonly label: string;
  readonly spoken: string | null;
}

/**
 * A size is named by its exact factor and, for a size the blogger asked for by number, that number too: a recipe that
 * makes 8 can be asked for at 16 servings, which is the same factor as 2× and a different thing to offer.
 */
function sizeKey(variant: CardVariant): string {
  return `${variant.factor.value}|${variant.servings ?? ''}`;
}

/**
 * The recipe card's controls (PP7.8, RND-003, ARCH-008), and everything a variant decides: the times row - the yield in
 * it changes with the size - the controls themselves, and the ingredients beside the method.
 *
 * **It does no arithmetic.** Every size in every unit system was worked out when page data was built; pressing a size or
 * a unit system only picks another variant that is already there, by the pair of keys the two controls hold, and shows
 * it. Nothing is multiplied, converted, or rounded in the browser, and a line the chosen variant could not change still
 * says why (`change`).
 *
 * **It is the one part of a post that wakes**, inside `@defer (on idle; hydrate on interaction)`, so its code is fetched
 * only when a reader uses it and the press that woke it is replayed. The server renders it in full, so the recipe is
 * complete without JavaScript at the size page data names (ARCH-008); a `<noscript>` says so, because without JavaScript
 * the controls are there and cannot answer.
 *
 * **Cook mode** makes the recipe easier to follow at the hob - the ingredients and steps are set larger - and asks the
 * browser to hold the screen awake where it can (Screen Wake Lock). "Screen stays on" is said only while a lock is
 * really held, and the lock is taken again when the reader comes back to the tab, because a hidden tab loses it. Every
 * browser API is touched only from a press or a listener a press registered, so none is reached while the server
 * renders (rendering.md).
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [PprButton],
  selector: 'pps-recipe-controls',
  host: { '[attr.data-cook]': 'cooking() ? "on" : null' },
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
    <div class="pps-recipe__tools">
      @if (sizes().length > 1) {
        <div class="pps-recipe__tool" role="group" [attr.aria-labelledby]="toolId('size')">
          <span
            class="pps-recipe__tool-label"
            [attr.id]="toolId('size')"
            [attr.lang]="wordsLanguage()"
            >{{ controlLabels.size }}</span
          >
          <div class="pps-recipe__pills">
            @for (size of sizes(); track size.key) {
              <button
                pprButton
                [attr.aria-pressed]="size.key === chosenSize() ? 'true' : 'false'"
                (click)="chooseSize(size.key)"
              >
                {{ size.label }}
                @if (size.spoken; as spoken) {
                  <span class="pps-recipe__spoken" [attr.lang]="wordsLanguage()">{{ spoken }}</span>
                }
              </button>
            }
          </div>
        </div>
      }
      @if (units().length > 1) {
        <div class="pps-recipe__tool" role="group" [attr.aria-labelledby]="toolId('units')">
          <span
            class="pps-recipe__tool-label"
            [attr.id]="toolId('units')"
            [attr.lang]="wordsLanguage()"
            >{{ controlLabels.units }}</span
          >
          <div class="pps-recipe__pills">
            @for (option of units(); track option.units) {
              <button
                pprButton
                [attr.lang]="wordsLanguage()"
                [attr.aria-pressed]="option.units === chosenUnits() ? 'true' : 'false'"
                (click)="chooseUnits(option.units)"
              >
                {{ option.label }}
                @if (option.spoken; as spoken) {
                  <span class="pps-recipe__spoken">{{ spoken }}</span>
                }
              </button>
            }
          </div>
        </div>
      }
      <div class="pps-recipe__tool pps-recipe__tool--cook">
        <button
          pprButton
          class="pps-recipe__cook"
          [attr.lang]="wordsLanguage()"
          [attr.aria-pressed]="cooking() ? 'true' : 'false'"
          (click)="toggleCook()"
        >
          {{ controlLabels.cook }}
        </button>
        <!--
          The region is always in the page, and only its words come and go: a status region added to the page already
          holding its words is announced by some screen readers and not by others (WCAG 2.2 AA 4.1.3).
        -->
        <span class="pps-recipe__awake" role="status" [attr.lang]="wordsLanguage()">{{
          screenStaysOn() ? screenStaysOnWords : ''
        }}</span>
      </div>
      <!--
        Only text, and never an element: a browser with scripting on parses a <noscript>'s contents as text, so an
        element inside one is in the template and not in the DOM, and hydration finds a node it did not render (NG0500).
        It is styled through the element itself, which a browser shows only when scripting is off.
      -->
      <noscript [attr.lang]="wordsLanguage()">{{ noScriptNote() }}</noscript>
    </div>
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
          <h3 class="pps-recipe__part" [attr.id]="partId('steps')" [attr.lang]="wordsLanguage()">
            {{ partHeadings.steps }}
          </h3>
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
export class RecipeControls {
  readonly card = input.required<RecipeCard>();
  /** The card's anchor (`recipe-1`), under which the controls name their labels; none, and they take no name. */
  readonly anchor = input.required<string | null>();
  readonly locale = input.required<string>();

  protected readonly makes = MAKES;
  protected readonly rounded = ROUNDED;
  protected readonly timeLabels = TIME_LABELS;
  protected readonly partHeadings = PART_HEADINGS;
  protected readonly controlLabels = CONTROL_LABELS;
  protected readonly screenStaysOnWords = SCREEN_STAYS_ON;
  /**
   * What a reader without JavaScript is told: of the controls above, the ones that are there. Cook mode alone is still
   * something to explain, so the note is never left out while a control a press cannot answer is shown.
   */
  protected readonly noScriptNote = computed(() =>
    this.switchable() ? NO_SCRIPT_NOTE : NO_SCRIPT_NOTE_COOK_ONLY,
  );

  protected readonly wordsLanguage = computed(() => fixedWordsLanguage(this.locale()));

  /** The variant the server rendered: page data's default, which both controls start on. */
  private readonly start = computed<CardVariant | undefined>(
    () => this.card().variants[this.card().defaultVariant],
  );

  /** What the reader has asked for, if anything: the two keys that together name one variant. */
  private readonly sizeAsked = signal<string | null>(null);
  private readonly unitsAsked = signal<CardUnits | null>(null);

  /** Each size the card offers, in page data's order, named once however many unit systems carry it. */
  protected readonly sizes = computed<readonly SizeOption[]>(() => {
    const seen = new Map<string, SizeOption>();
    for (const variant of this.card().variants) {
      const key = sizeKey(variant);
      if (!seen.has(key)) {
        seen.set(key, {
          key,
          label: variant.factor.text,
          spoken: variant.servings === null ? (SIZE_SPOKEN[variant.factor.value] ?? null) : null,
        });
      }
    }
    return [...seen.values()];
  });

  /** Each unit system the card offers, in the contract's order, and only those its variants really carry. */
  protected readonly units = computed<readonly UnitsOption[]>(() => {
    const carried = new Set(this.card().variants.map((variant) => variant.units));
    return (['as-written', 'us', 'metric'] as const)
      .filter((units) => carried.has(units))
      .map((units) => ({ units, ...UNITS_WORDS[units] }));
  });

  /**
   * The variant shown: the one answering to both keys. Until a reader presses anything the keys are the default
   * variant's own, so the browser shows exactly what the server rendered. A pair no variant answers to - which page data
   * should never hold - keeps the default rather than empty the card.
   */
  protected readonly shown = computed<CardVariant | undefined>(() => {
    const start = this.start();
    const size = this.sizeAsked() ?? (start === undefined ? null : sizeKey(start));
    const units = this.unitsAsked() ?? start?.units ?? null;
    return this.variantFor(size, units) ?? start;
  });

  /**
   * Which size and unit system read as pressed: the shown variant's own, never what was asked for. The two are the same
   * unless a pair named no variant, and then a reader must see which one they are looking at, not which they asked for.
   */
  protected readonly chosenSize = computed(() => {
    const shown = this.shown();
    return shown === undefined ? null : sizeKey(shown);
  });
  protected readonly chosenUnits = computed(() => this.shown()?.units ?? null);

  /** Whether there is anything to switch between: one size in one unit system is nothing to offer. */
  protected readonly switchable = computed(
    () => this.sizes().length > 1 || this.units().length > 1,
  );

  /**
   * An ask that names a variant is taken; one that names none - a size page data carries in some unit systems and not
   * others - leaves everything as it was, rather than drop the reader somewhere they did not ask for.
   */
  protected chooseSize(key: string): void {
    if (this.variantFor(key, this.chosenUnits()) !== undefined) {
      this.sizeAsked.set(key);
    }
  }

  protected chooseUnits(units: CardUnits): void {
    if (this.variantFor(this.chosenSize(), units) !== undefined) {
      this.unitsAsked.set(units);
    }
  }

  private variantFor(size: string | null, units: CardUnits | null): CardVariant | undefined {
    if (size === null || units === null) {
      return undefined;
    }
    return this.card().variants.find(
      (variant) => variant.units === units && sizeKey(variant) === size,
    );
  }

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
   * The steps of the shown variant's own unit system: steps never scale, only their temperatures convert. Page data is
   * meant to carry a set for every unit system a variant uses, but nothing on this tier can check that, so a card whose
   * set is missing falls back to the blogger's own words rather than show a recipe with no method at all.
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

  /** Whether cook mode is on, and whether the browser is really holding the screen awake for it. */
  protected readonly cooking = signal(false);
  protected readonly screenStaysOn = signal(false);

  private lock: WakeLockSentinel | null = null;
  /** Whether a lock has been asked for and not yet answered: a second ask would strand the first (PP7.8 review). */
  private asking = false;
  private watching = false;
  private readonly destroyed = inject(DestroyRef);
  // Angular's own document, never the global: this file renders on the server too (rendering.md). Nothing below reaches
  // it while it does, because a press is the only way in.
  private readonly document = inject(DOCUMENT);

  protected toggleCook(): void {
    const cooking = !this.cooking();
    this.cooking.set(cooking);
    if (cooking) {
      this.watch();
      void this.hold();
    } else {
      void this.release();
    }
  }

  /**
   * Takes the screen's wake lock if the browser has one. Nothing here runs while the server renders: a press is the only
   * way in. A browser without the lock, or one that refuses it, leaves cook mode on with the screen unpromised, which is
   * why "Screen stays on" is said only when a lock is really held.
   *
   * Asking is not instant - on a phone it is a call to the platform - so only one ask is ever out: without that, a
   * reader tapping cook mode off and on again while the first ask is still out would be given a second lock, and the
   * first would be held for the life of the page with cook mode reading off (PP7.8 review). A lock that arrives for a
   * reader who has since turned cook mode off is released at once, and every lock's own `release` event is believed only
   * while that lock is still the one being held, because the event arrives after the fact and may be a older lock's.
   */
  private async hold(): Promise<void> {
    // eslint-disable-next-line no-restricted-globals -- a press, or a listener a press registered, is the only way in.
    if (this.lock !== null || this.asking || !('wakeLock' in navigator)) {
      return;
    }
    this.asking = true;
    let lock: WakeLockSentinel;
    try {
      // eslint-disable-next-line no-restricted-globals -- as above: never reached while the server renders.
      lock = await navigator.wakeLock.request('screen');
    } catch {
      this.screenStaysOn.set(false);
      return;
    } finally {
      this.asking = false;
    }
    if (!this.cooking()) {
      await this.let(lock);
      return;
    }
    this.lock = lock;
    this.screenStaysOn.set(true);
    // The browser drops the lock when the tab is hidden, and says so; it is taken again on the reader's return.
    lock.addEventListener(
      'release',
      () => {
        if (this.lock !== lock) {
          return;
        }
        this.lock = null;
        this.screenStaysOn.set(false);
      },
      { once: true },
    );
  }

  private async release(): Promise<void> {
    const lock = this.lock;
    this.lock = null;
    this.screenStaysOn.set(false);
    await this.let(lock);
  }

  /** Lets a lock go, whether or not the browser still has it to give back. */
  private async let(lock: WakeLockSentinel | null): Promise<void> {
    try {
      await lock?.release();
    } catch {
      // A lock the browser has already dropped is nothing to answer for.
    }
  }

  /** Watches for the reader coming back to the tab, once, from the press that turned cook mode on. */
  private watch(): void {
    if (this.watching) {
      return;
    }
    this.watching = true;
    const back = (): void => {
      if (this.cooking() && this.document.visibilityState === 'visible') {
        void this.hold();
      }
    };
    this.document.addEventListener('visibilitychange', back);
    this.destroyed.onDestroy(() => {
      this.document.removeEventListener('visibilitychange', back);
      void this.release();
    });
  }

  /** A control's label id under the card's anchor (`recipe-1-size`); with no anchor, no id. */
  protected toolId(part: 'size' | 'units'): string | null {
    return cardId(this.anchor(), part);
  }

  /** A part's heading id under the card's anchor (`recipe-1-ingredients`); with no anchor, no id. */
  protected partId(part: keyof typeof PART_HEADINGS): string | null {
    return cardId(this.anchor(), part);
  }
}
