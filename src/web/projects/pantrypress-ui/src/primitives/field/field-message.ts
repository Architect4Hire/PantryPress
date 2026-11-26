import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * A line under a control that is about it (PP4.14): an error, or a warning that asks for a look without stopping
 * anything ("We couldn't read the amount in this line"). For a control that has no `pp-field` of its own, such as one
 * row of a list: the caller gives the line its `messageId` and points the control's `aria-describedby` at it, and
 * `aria-invalid` for an error only. An icon and a spoken word go with the text, so the tone is never told by color alone.
 * The words come from the caller in plain language; the primitive never invents them.
 */
@Component({
  selector: 'pp-field-message',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg
      class="icon"
      viewBox="0 0 20 20"
      width="16"
      height="16"
      aria-hidden="true"
      focusable="false"
    >
      @if (tone() === 'danger') {
        <path
          fill="currentColor"
          d="M10 1.5a8.5 8.5 0 1 0 0 17 8.5 8.5 0 0 0 0-17Zm-.9 4.25h1.8v5.5H9.1v-5.5Zm.9 9.25a1.15 1.15 0 1 1 0-2.3 1.15 1.15 0 0 1 0 2.3Z"
        />
      } @else {
        <path
          fill="currentColor"
          d="M10 1.75c.5 0 .95.27 1.2.7l7.3 12.9a1.4 1.4 0 0 1-1.2 2.1H2.7a1.4 1.4 0 0 1-1.2-2.1l7.3-12.9c.25-.43.7-.7 1.2-.7Zm-.9 5v5h1.8v-5H9.1Zm.9 8.4a1.1 1.1 0 1 0 0-2.2 1.1 1.1 0 0 0 0 2.2Z"
        />
      }
    </svg>
    <span class="words"
      ><span class="visually-hidden">{{ tone() === 'danger' ? 'Error: ' : 'Warning: ' }}</span
      >{{ message() }}</span
    >
  `,
  styleUrls: ['./field-message.css', '../shared/visually-hidden.css'],
  host: { '[id]': 'messageId()', '[attr.data-tone]': 'tone()' },
})
export class PpFieldMessage {
  readonly messageId = input.required<string>();
  readonly message = input.required<string>();
  readonly tone = input<'danger' | 'warning'>('danger');
}
