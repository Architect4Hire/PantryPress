import {
  ChangeDetectionStrategy,
  Component,
  Directive,
  input,
  ViewEncapsulation,
} from '@angular/core';

export type PprHeadingLevel = 2 | 3 | 4;

/** Marks what a card shows above its heading, usually a `ppr-image`: `<ppr-image pprCardMedia … />`. */
@Directive({ selector: '[pprCardMedia]' })
export class PprCardMedia {}

/**
 * A post's card (PP7.4a): one `<article>` whose heading is its one link, stretched over the whole card, so a reader
 * tabs to it once and can press anywhere on it. The heading's level is the caller's, where the card sits in the page.
 * The heading comes first, as it is read; the photo is shown above it. A link or control inside the content stays its
 * own; the cost of one link for the whole card is that its words cannot be selected.
 */
@Component({
  selector: 'ppr-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  host: { class: 'ppr-card' },
  template: `
    <article class="ppr-card__article">
      @switch (level()) {
        @case (2) {
          <h2 class="ppr-card__heading">
            <a class="ppr-card__link" [href]="href()">{{ heading() }}</a>
          </h2>
        }
        @case (3) {
          <h3 class="ppr-card__heading">
            <a class="ppr-card__link" [href]="href()">{{ heading() }}</a>
          </h3>
        }
        @default {
          <h4 class="ppr-card__heading">
            <a class="ppr-card__link" [href]="href()">{{ heading() }}</a>
          </h4>
        }
      }
      <div class="ppr-card__media"><ng-content select="[pprCardMedia]" /></div>
      <div class="ppr-card__body"><ng-content /></div>
    </article>
  `,
})
export class PprCard {
  readonly href = input.required<string>();
  readonly heading = input.required<string>();
  readonly level = input<PprHeadingLevel>(3);
}
