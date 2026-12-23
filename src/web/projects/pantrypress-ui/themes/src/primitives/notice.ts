import { ChangeDetectionStrategy, Component, input, ViewEncapsulation } from '@angular/core';
import { PprHeadingLevel } from './card';

export type PprNoticeTone = 'default' | 'highlight';

/**
 * A short message set apart from the words around it (PP7.4a): a form's answer, a note on a page. A box, not a landmark,
 * so many on a page never crowd the reader's landmarks. Default sits on the raised surface with an accent rule;
 * highlight on the highlight color, where everything inside takes the highlight's ink (design-system.md). A notice that
 * appears after the page has loaded, as an island's answer, says so to a screen reader with `role="status"`.
 */
@Component({
  selector: 'ppr-notice',
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  host: { class: 'ppr-notice', '[attr.data-tone]': 'tone()' },
  template: `
    @if (heading(); as heading) {
      @switch (level()) {
        @case (2) {
          <h2 class="ppr-notice__heading">{{ heading }}</h2>
        }
        @case (3) {
          <h3 class="ppr-notice__heading">{{ heading }}</h3>
        }
        @default {
          <h4 class="ppr-notice__heading">{{ heading }}</h4>
        }
      }
    }
    <div class="ppr-notice__body"><ng-content /></div>
  `,
})
export class PprNotice {
  readonly tone = input<PprNoticeTone>('default');
  readonly heading = input<string | null>(null);
  readonly level = input<PprHeadingLevel>(2);
}
