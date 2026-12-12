import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Static words: rendered on the server, never hydrated. */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'pps-hello-body',
  template: `
    @for (paragraph of paragraphs(); track $index) {
      <p>{{ paragraph }}</p>
    }
  `,
})
export class HelloBody {
  readonly paragraphs = input.required<readonly string[]>();
}
