import { DOCUMENT } from '@angular/common';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  signal,
} from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { PpPageHeader } from '@pantrypress/ui';
import { MEDIA_LIBRARY, type MediaItem } from '../../core/media/media-library';
import type { BlockDocument } from '../../core/posts/block-document';
import { EVERY_BLOCK } from '../../core/posts/block-document.examples';
import { BlockEditor } from '../posts/editor/block-editor';

const DOCUMENTS: Readonly<Record<string, BlockDocument | null>> = {
  every: EVERY_BLOCK as unknown as BlockDocument,
  empty: null,
  // A block the editor has no place for: it must show the rest read-only and change nothing.
  unreadable: {
    version: 1,
    doc: {
      type: 'doc',
      content: [
        { type: 'table' },
        { type: 'paragraph', content: [{ type: 'text', text: 'Kept' }] },
      ],
    },
  } as unknown as BlockDocument,
};

/** Photos to choose from in the sandbox, until the media library exists (PP6): ids are lower-case GUIDs. */
export const SAMPLE_PHOTOS: readonly MediaItem[] = [
  {
    id: '3f2b8c1e-5d4a-4e6f-9a7b-1c2d3e4f5a6b',
    name: 'Apple pie on a rack',
    width: 1600,
    height: 1067,
  },
  { id: '0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e', name: 'Sliced apples', width: 1200, height: 1200 },
  { id: 'a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d', name: 'Lattice crust', width: 1000, height: 1500 },
];

/**
 * The block editor on a page of its own (PP5.7), for people to try and for `e2e/block-editor.e2e.ts`, before the post
 * screen (PP5.11) exists, with sample photos (PP5.8) and the recipes of a site named `sandbox`, which only a test that
 * stands in for the API answers for. Development builds only (`dev-routes.ts`). `?doc=every|empty|unreadable`, `?readonly`, and
 * `?mode=light|dark` choose what it shows; the body the editor last gave back is printed under it.
 */
@Component({
  selector: 'ppa-editor-sandbox',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PpPageHeader, BlockEditor],
  providers: [
    {
      provide: MEDIA_LIBRARY,
      useValue: {
        list: () =>
          Promise.resolve({
            ok: true,
            status: 200,
            value: { items: SAMPLE_PHOTOS, nextCursor: null },
          }),
      },
    },
  ],
  template: `
    <main class="sandbox">
      <pp-page-header heading="Block editor sandbox" />
      <ppa-block-editor
        label="Post"
        [document]="document"
        [readonly]="readonly"
        siteSlug="sandbox"
        (documentChange)="changed.set($event)"
      />
      <h2 class="sandbox-heading">What the editor gave back</h2>
      <pre class="sandbox-output" data-testid="document" tabindex="0">{{ output() }}</pre>
    </main>
  `,
  styles: `
    .sandbox {
      display: grid;
      gap: var(--space-4);
      max-inline-size: 60rem;
      margin-inline: auto;
      padding: var(--space-5) var(--space-4);
    }
    .sandbox-heading {
      margin: 0;
      font-size: var(--text-3);
    }
    .sandbox-output {
      overflow: auto;
      max-block-size: 20rem;
      margin: 0;
      padding: var(--space-3);
      border: 1px solid var(--line);
      border-radius: var(--r);
      background: var(--surface-2);
      color: var(--ink);
      font-size: var(--text-1);
    }
  `,
})
export class EditorSandbox {
  private readonly query = inject(ActivatedRoute).snapshot.queryParamMap;

  protected readonly document = DOCUMENTS[this.query.get('doc') ?? 'every'] ?? null;
  protected readonly readonly = this.query.has('readonly');
  protected readonly changed = signal<BlockDocument | null>(null);
  protected readonly output = computed(() =>
    JSON.stringify(this.changed() ?? 'No change yet', null, 2),
  );

  constructor() {
    const mode = this.query.get('mode');
    const root = inject(DOCUMENT).documentElement;
    if (mode === 'light' || mode === 'dark') {
      afterNextRender(() => root.setAttribute('data-mode', mode));
      inject(DestroyRef).onDestroy(() => root.removeAttribute('data-mode'));
    }
  }
}
