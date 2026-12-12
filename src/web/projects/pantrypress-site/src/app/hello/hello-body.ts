import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { BodyHtml } from '../page-data/body-html';
import { HtmlSegment } from '../page-data/generated/page-data';

/**
 * Static words: rendered on the server, never hydrated. The post's HTML segments go in through `ppsBodyHtml`, the one
 * place the site inserts HTML (PP7.3).
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [BodyHtml],
  selector: 'pps-hello-body',
  template: `
    @for (paragraph of paragraphs(); track $index) {
      <p>{{ paragraph }}</p>
    }
    @for (segment of segments(); track $index) {
      <div [ppsBodyHtml]="segment"></div>
    }
  `,
})
export class HelloBody {
  readonly paragraphs = input.required<readonly string[]>();

  readonly segments = input<readonly HtmlSegment[]>([]);
}
