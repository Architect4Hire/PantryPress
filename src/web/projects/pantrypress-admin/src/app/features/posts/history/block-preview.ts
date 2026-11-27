import { ChangeDetectionStrategy, Component, forwardRef, input } from '@angular/core';
import type { PreviewBlock } from './revision-changes';

/**
 * One block of a kept version, drawn to be read (PP5.12): paragraphs, headings, lists, quotes, and callouts as words, and
 * a photo, gallery, video, or recipe card as a line naming it. Built from `previewOf`, so the template knows nothing of
 * the editor's node shapes and nothing it draws is HTML from anywhere. A heading is drawn as a strong line, never a page
 * heading, so a comparison adds nothing to the page's outline. Links are drawn as words: a preview is not a way out.
 */
@Component({
  selector: 'ppa-block-preview',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // It draws itself for a nested list and for what a callout holds.
  imports: [forwardRef(() => BlockPreview)],
  template: `
    @let node = block();
    @switch (node.kind) {
      @case ('paragraph') {
        <p class="paragraph">
          @for (run of node.runs; track $index) {
            <span [class.bold]="run.bold" [class.italic]="run.italic" [class.link]="run.link">{{
              run.text
            }}</span>
          } @empty {
            <span class="quiet">An empty line</span>
          }
        </p>
      }
      @case ('heading') {
        <p class="heading" [attr.data-level]="node.level">{{ node.text }}</p>
      }
      @case ('list') {
        @if (node.ordered) {
          <ol class="list" [attr.start]="node.start">
            @for (item of node.items; track $index) {
              <li>
                @for (run of item.runs; track $index) {
                  <span
                    [class.bold]="run.bold"
                    [class.italic]="run.italic"
                    [class.link]="run.link"
                    >{{ run.text }}</span
                  >
                }
                @if (item.nested; as nested) {
                  <ppa-block-preview [block]="nested" />
                }
              </li>
            }
          </ol>
        } @else {
          <ul class="list">
            @for (item of node.items; track $index) {
              <li>
                @for (run of item.runs; track $index) {
                  <span
                    [class.bold]="run.bold"
                    [class.italic]="run.italic"
                    [class.link]="run.link"
                    >{{ run.text }}</span
                  >
                }
                @if (item.nested; as nested) {
                  <ppa-block-preview [block]="nested" />
                }
              </li>
            }
          </ul>
        }
      }
      @case ('quote') {
        <blockquote class="quote">
          @for (paragraph of node.paragraphs; track $index) {
            <p class="paragraph">
              @for (run of paragraph; track $index) {
                <span [class.bold]="run.bold" [class.italic]="run.italic" [class.link]="run.link">{{
                  run.text
                }}</span>
              }
            </p>
          }
        </blockquote>
      }
      @case ('callout') {
        <div class="callout">
          <p class="callout-label">{{ node.label }}</p>
          @for (child of node.children; track $index) {
            <ppa-block-preview [block]="child" />
          }
        </div>
      }
      @case ('item') {
        <p class="item">{{ node.text }}</p>
      }
      @case ('divider') {
        <p class="item">Divider</p>
      }
    }
  `,
  styleUrl: './block-preview.css',
})
export class BlockPreview {
  readonly block = input.required<PreviewBlock>();
}
