import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  computed,
  effect,
  inject,
  input,
  model,
  output,
  signal,
  untracked,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  PpButton,
  PpDialog,
  PpEmptyState,
  PpField,
  PpNotice,
  PpProgress,
  PpTextarea,
  PpToaster,
} from '@pantrypress/ui';
import { MEDIA_LIBRARY, type MediaItem } from '../../../core/media/media-library';
import { BLOCK_DOCUMENT_LIMITS, type BlockImage } from '../../../core/posts/block-document';
import type { SelectedBlock } from './block-editor-handle';

let nextPhotoDialog = 0;

type Library =
  | { readonly kind: 'loading' }
  | {
      readonly kind: 'ready';
      readonly items: readonly MediaItem[];
      readonly nextCursor: string | null;
      /** A later page is being asked for, or could not be had. */
      readonly more: 'idle' | 'loading' | 'failed';
    }
  | { readonly kind: 'failed' };

interface Row {
  readonly mediaId: string;
  readonly alt: FormControl<string>;
}

export const ALT_HINT =
  "Say what the photo shows, for people who can't see it. Leave it empty only if the photo is there for decoration.";
export const NO_PHOTO = 'Choose a photo.';
export const TOO_FEW = `A gallery needs at least ${BLOCK_DOCUMENT_LIMITS.minGalleryImages} photos. For one photo, add a photo instead.`;
export const TOO_MANY = `A gallery holds up to ${BLOCK_DOCUMENT_LIMITS.maxGalleryImages} photos.`;

/**
 * Choosing a photo or a gallery's photos (PP5.8, PP6.9, MED-003): from the site's ready photos, newest first, each shown
 * with its picture and its name, a page at a time with Show more photos. Each chosen photo gets this post's words for it -
 * its alt text, offered from the photo's own words when it has some, and left empty only for decoration, as the readiness
 * check will warn (PP5.13). A gallery's photos are put in order with Move up and Move down, never by dragging. Nothing
 * changes in the post until the primary button is pressed. A post's featured and pinnable images (PP6.9) choose one photo
 * here too, with their own heading and words.
 */
@Component({
  selector: 'ppa-photo-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    NgTemplateOutlet,
    ReactiveFormsModule,
    PpButton,
    PpDialog,
    PpEmptyState,
    PpField,
    PpNotice,
    PpProgress,
    PpTextarea,
  ],
  template: `
    <pp-dialog [(open)]="open" [heading]="heading()" size="lg">
      @switch (library().kind) {
        @case ('loading') {
          <pp-progress label="Loading your photos" />
        }
        @case ('failed') {
          <pp-notice tone="danger" heading="Your photos couldn't be loaded" announce>
            <p class="text">Check your connection and try again.</p>
            <button pp-button size="sm" (click)="load()">Try again</button>
          </pp-notice>
        }
        @case ('ready') {
          <div class="body">
            @if (items().length === 0 && rows().length === 0) {
              <pp-empty-state
                heading="No photos ready yet"
                description="Upload photos to your library. Once they've been checked and are ready, you can choose them here."
                [level]="3"
              >
                <div class="empty-actions">
                  @if (libraryLink(); as link) {
                    <a pp-button [href]="link" target="_blank" rel="noopener">
                      Open your photos in a new tab
                    </a>
                  }
                  <button pp-button (click)="load()">Look again</button>
                </div>
              </pp-empty-state>
            } @else if (items().length > 0) {
              <fieldset class="choose" [attr.aria-describedby]="error() ? errorId : null">
                <legend class="legend">
                  {{ kind() === 'image' ? 'Choose a photo' : 'Choose photos for the gallery' }}
                </legend>
                <ul class="tiles">
                  @for (item of items(); track item.id) {
                    <li>
                      @if (kind() === 'image') {
                        <label class="tile">
                          <input
                            type="radio"
                            class="pick"
                            [name]="idPrefix + '-photo'"
                            [value]="item.id"
                            [formControl]="chosen"
                          />
                          <ng-container *ngTemplateOutlet="tile; context: { $implicit: item }" />
                        </label>
                      } @else {
                        <label class="tile">
                          <input
                            type="checkbox"
                            class="pick"
                            [checked]="isChosen(item.id)"
                            (change)="toggle(item.id, $any($event.target).checked)"
                          />
                          <ng-container *ngTemplateOutlet="tile; context: { $implicit: item }" />
                        </label>
                      }
                    </li>
                  }
                </ul>
              </fieldset>
              @if (error(); as error) {
                <pp-notice tone="danger" announce>
                  <p class="text" [id]="errorId">{{ error }}</p>
                </pp-notice>
              }
              @if (more() === 'failed') {
                <pp-notice tone="danger" announce>
                  <p class="text">
                    More photos couldn't be loaded. Check your connection and try again.
                  </p>
                </pp-notice>
              }
              @if (hasMore()) {
                <div class="more">
                  <button pp-button size="sm" [busy]="more() === 'loading'" (click)="loadMore()">
                    Show more photos
                  </button>
                </div>
              }
            }

            @if (rows().length > 0) {
              <section class="rows" aria-labelledby="photo-rows-heading">
                <h3 class="rows-heading" id="photo-rows-heading">
                  {{ kind() === 'image' ? 'Describe the photo' : 'In this gallery, in order' }}
                </h3>
                @for (
                  row of rows();
                  track row.mediaId;
                  let i = $index, first = $first, last = $last
                ) {
                  <div class="row">
                    <pp-field
                      [label]="wordsLabel() ?? 'Description of ' + nameOf(row.mediaId)"
                      [hint]="wordsHint()"
                      optional
                    >
                      <textarea
                        pp-textarea
                        rows="2"
                        [id]="rowId('alt', row.mediaId)"
                        [formControl]="row.alt"
                        [attr.maxlength]="maxAlt"
                      ></textarea>
                    </pp-field>
                    @if (kind() === 'gallery') {
                      <div class="row-actions">
                        <button
                          pp-button
                          size="sm"
                          [id]="rowId('up', row.mediaId)"
                          [disabled]="first"
                          [attr.aria-label]="'Move ' + nameOf(row.mediaId) + ' up'"
                          (click)="move(i, -1)"
                        >
                          Move up
                        </button>
                        <button
                          pp-button
                          size="sm"
                          [id]="rowId('down', row.mediaId)"
                          [disabled]="last"
                          [attr.aria-label]="'Move ' + nameOf(row.mediaId) + ' down'"
                          (click)="move(i, 1)"
                        >
                          Move down
                        </button>
                        <button
                          pp-button
                          size="sm"
                          variant="quiet"
                          [attr.aria-label]="'Remove ' + nameOf(row.mediaId)"
                          (click)="removeRow(i)"
                        >
                          Remove
                        </button>
                      </div>
                    }
                  </div>
                }
              </section>
            }
          </div>
        }
      }
      <div ppDialogActions class="actions">
        @if (current()) {
          <button pp-button variant="quiet" (click)="removeBlock()">
            {{ kind() === 'image' ? 'Remove photo' : 'Remove gallery' }}
          </button>
        }
        <button pp-button (click)="open.set(false)">Cancel</button>
        @if (library().kind === 'ready' && (items().length > 0 || rows().length > 0)) {
          <button pp-button variant="primary" (click)="submit()">
            {{ current() ? 'Save' : kind() === 'image' ? 'Add photo' : 'Add gallery' }}
          </button>
        }
      </div>
    </pp-dialog>
    <ng-template #tile let-item>
      <span class="picture" aria-hidden="true">
        @if (item.previewUrl) {
          <img [src]="item.previewUrl" alt="" loading="lazy" decoding="async" />
        }
      </span>
      <span class="words">
        <span class="name">{{ item.name }}</span>
        <span class="size">{{ size(item) }}</span>
      </span>
    </ng-template>
  `,
  styles: `
    .body,
    .rows {
      display: grid;
      gap: var(--space-4);
    }
    .choose {
      display: grid;
      gap: var(--space-2);
      margin: 0;
      padding: 0;
      border: 0;
      min-inline-size: 0;
    }
    .tiles {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(9rem, 1fr));
      gap: var(--space-3);
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .tile {
      position: relative;
      display: grid;
      gap: var(--space-1);
      padding: var(--space-2);
      border: 1px solid var(--line-subtle);
      border-radius: var(--r);
      cursor: pointer;
    }
    .tile:has(.pick:checked) {
      border-color: var(--accent);
      box-shadow: 0 0 0 1px var(--accent);
    }
    .tile:has(.pick:focus-visible) {
      outline: 2px solid var(--focus);
      outline-offset: 2px;
    }
    .pick {
      position: absolute;
      inset-block-start: var(--space-3);
      inset-inline-start: var(--space-3);
      inline-size: 1.25rem;
      block-size: 1.25rem;
      margin: 0;
      accent-color: var(--accent);
    }
    .picture {
      display: block;
      aspect-ratio: 4 / 3;
      overflow: hidden;
      border-radius: var(--r-sm);
      background: var(--surface-2);
    }
    .picture img {
      display: block;
      inline-size: 100%;
      block-size: 100%;
      object-fit: cover;
    }
    .words {
      display: grid;
      min-inline-size: 0;
    }
    .name {
      overflow-wrap: anywhere;
      font-size: var(--text-1);
    }
    .size {
      color: var(--muted);
      font-size: var(--text-0);
    }
    .more,
    .empty-actions {
      display: flex;
      flex-wrap: wrap;
      justify-content: center;
      gap: var(--space-2);
    }
    .legend,
    .rows-heading {
      margin: 0 0 var(--space-2);
      font-size: var(--text-2);
      font-weight: 600;
    }
    .row {
      display: grid;
      gap: var(--space-2);
      padding-block-end: var(--space-3);
      border-block-end: 1px solid var(--line-subtle);
    }
    .row-actions,
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
    }
    .actions {
      justify-content: flex-end;
    }
    .text {
      margin: 0 0 var(--space-2);
    }
  `,
})
export class PhotoDialog {
  readonly open = model(false);
  readonly kind = input<'image' | 'gallery'>('image');
  /** The photo or gallery being changed; null to add one. */
  readonly current = input<SelectedBlock | null>(null);
  readonly siteSlug = input<string | null>(null);
  /** The heading over a single photo's choice, for a post's own images: "Choose the featured image". */
  readonly imageHeading = input<string | null>(null);
  /** The words box's hint for a single photo, for a post's own images; the photo block's hint otherwise. */
  readonly wordsHint = input<string>(ALT_HINT);
  /**
   * Whether a photo's own words are offered as the post's when it is chosen: they describe the photo, which is what a
   * photo block and the featured image want, and not what Pinterest shows.
   */
  readonly offerOwnWords = input(true);
  /** The words box's label for a single photo; "Description of" the photo's name otherwise. */
  readonly wordsLabel = input<string | null>(null);

  readonly done = output<SelectedBlock>();
  readonly remove = output<void>();

  private readonly media = inject(MEDIA_LIBRARY);
  private readonly toaster = inject(PpToaster);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly idPrefix = `ppa-photo-${++nextPhotoDialog}`;
  protected readonly errorId = `${this.idPrefix}-error`;

  protected readonly maxAlt = BLOCK_DOCUMENT_LIMITS.maxAltLength;
  protected readonly library = signal<Library>({ kind: 'loading' });
  protected readonly rows = signal<readonly Row[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly chosen = new FormControl<string | null>(null);

  protected readonly items = computed(() => {
    const library = this.library();
    return library.kind === 'ready' ? library.items : [];
  });
  protected readonly more = computed(() => {
    const library = this.library();
    return library.kind === 'ready' ? library.more : 'idle';
  });
  protected readonly hasMore = computed(() => {
    const library = this.library();
    return library.kind === 'ready' && library.nextCursor !== null;
  });
  /** The Photos screen, opened beside the post so nothing typed is left. */
  protected readonly libraryLink = computed(() => {
    const slug = this.siteSlug();
    return slug === null ? null : `/dashboard/sites/${encodeURIComponent(slug)}/media`;
  });
  protected readonly heading = computed(
    () =>
      this.imageHeading() ??
      (this.kind() === 'image'
        ? this.current()
          ? 'Edit photo'
          : 'Add a photo'
        : this.current()
          ? 'Edit gallery'
          : 'Add a gallery'),
  );

  constructor() {
    // Each opening starts from the block as it is, with the library read again.
    effect(() => {
      if (this.open()) {
        untracked(() => this.start());
      }
    });
    // Choosing a photo for a single photo block keeps the words already typed for it.
    this.chosen.valueChanges.subscribe((id) => {
      if (this.kind() === 'image' && id !== null) {
        // The words already typed are kept; with none typed, the photo's own words are offered.
        const typed = this.rows()[0]?.alt.value ?? '';
        const alt = typed !== '' ? typed : this.ownWords(id);
        this.rows.set([{ mediaId: id, alt: new FormControl(alt, { nonNullable: true }) }]);
        this.error.set(null);
      }
    });
  }

  private start(): void {
    const current = this.current();
    const images: readonly BlockImage[] =
      current?.type === 'image'
        ? [current.image]
        : current?.type === 'gallery'
          ? current.images
          : [];
    this.rows.set(
      images.map((image) => ({
        mediaId: image.mediaId,
        alt: new FormControl(image.alt, { nonNullable: true }),
      })),
    );
    this.chosen.setValue(images[0]?.mediaId ?? null, { emitEvent: false });
    this.error.set(null);
    void this.load();
  }

  protected async load(): Promise<void> {
    const slug = this.siteSlug();
    this.library.set({ kind: 'loading' });
    if (slug === null) {
      this.library.set({ kind: 'ready', items: [], nextCursor: null, more: 'idle' });
      return;
    }
    const result = await this.media.list(slug);
    this.library.set(
      result.ok
        ? {
            kind: 'ready',
            items: result.value.items,
            nextCursor: result.value.nextCursor,
            more: 'idle',
          }
        : { kind: 'failed' },
    );
  }

  /** The next page, added below; focus stays on the button, which stays while there is more. */
  protected async loadMore(): Promise<void> {
    const library = this.library();
    const slug = this.siteSlug();
    if (
      library.kind !== 'ready' ||
      library.nextCursor === null ||
      library.more === 'loading' ||
      slug === null
    ) {
      return;
    }
    this.library.set({ ...library, more: 'loading' });
    const result = await this.media.list(slug, library.nextCursor);
    const now = this.library();
    if (now.kind !== 'ready') {
      return;
    }
    if (result.ok) {
      // A photo uploaded meanwhile moves the list, so one already shown may come again; it is shown once.
      const seen = new Set(now.items.map((item) => item.id));
      const added = result.value.items.filter((item) => !seen.has(item.id));
      this.library.set({
        kind: 'ready',
        items: [...now.items, ...added],
        nextCursor: result.value.nextCursor,
        more: 'idle',
      });
      this.toaster.announce(
        added.length === 1 ? '1 more photo shown.' : `${added.length} more photos shown.`,
      );
    } else {
      this.library.set({ ...now, more: 'failed' });
    }
  }

  private ownWords(mediaId: string): string {
    if (!this.offerOwnWords()) {
      return '';
    }
    return this.items().find((item) => item.id === mediaId)?.altText ?? '';
  }

  protected size(item: MediaItem): string {
    return `${item.width} × ${item.height}`;
  }

  protected nameOf(mediaId: string): string {
    return this.items().find((item) => item.id === mediaId)?.name ?? 'a photo from your library';
  }

  protected isChosen(mediaId: string): boolean {
    return this.rows().some((row) => row.mediaId === mediaId);
  }

  protected toggle(mediaId: string, chosen: boolean): void {
    const rows = this.rows();
    if (chosen && !this.isChosen(mediaId)) {
      this.rows.set([
        ...rows,
        { mediaId, alt: new FormControl(this.ownWords(mediaId), { nonNullable: true }) },
      ]);
    } else if (!chosen) {
      this.rows.set(rows.filter((row) => row.mediaId !== mediaId));
    }
    this.error.set(null);
  }

  protected rowId(part: 'alt' | 'up' | 'down', mediaId: string): string {
    return `${this.idPrefix}-${part}-${mediaId}`;
  }

  /**
   * Moves a photo one place, keeping focus with it - on the same button, or the other one once it reaches an end, where
   * this one is disabled - and says where it went (frontend.md, "Lists in an autosaved editor").
   */
  protected move(index: number, by: -1 | 1): void {
    const rows = [...this.rows()];
    const to = index + by;
    if (to < 0 || to >= rows.length) {
      return;
    }
    [rows[index], rows[to]] = [rows[to], rows[index]];
    this.rows.set(rows);
    const id = rows[to].mediaId;
    const atEnd = to === 0 || to === rows.length - 1;
    const button = atEnd ? (by < 0 ? 'down' : 'up') : by < 0 ? 'up' : 'down';
    this.focusAfterRender(rows.length > 1 ? this.rowId(button, id) : this.rowId('alt', id));
    this.toaster.announce(`Moved ${this.nameOf(id)}. Now photo ${to + 1} of ${rows.length}.`);
  }

  /** Takes a photo out of the gallery; focus goes to the next one's words, or the list of photos. */
  protected removeRow(index: number): void {
    const removed = this.rows()[index];
    this.toggle(removed.mediaId, false);
    const next = this.rows()[Math.min(index, this.rows().length - 1)];
    this.focusAfterRender(next ? this.rowId('alt', next.mediaId) : null);
    this.toaster.announce(`Removed ${this.nameOf(removed.mediaId)} from the gallery.`);
  }

  private focusAfterRender(id: string | null): void {
    afterNextRender(
      () => {
        const root = this.host.nativeElement;
        const target =
          (id === null ? null : root.querySelector<HTMLElement>(`[id="${id}"]`)) ??
          root.querySelector<HTMLElement>('.choose input');
        target?.focus();
      },
      { injector: this.injector },
    );
  }

  protected submit(): void {
    const images = this.rows().map((row) => ({ mediaId: row.mediaId, alt: row.alt.value }));
    if (this.kind() === 'image') {
      if (images.length !== 1) {
        this.error.set(NO_PHOTO);
        return;
      }
      this.finish({ type: 'image', image: images[0] });
      return;
    }
    if (images.length < BLOCK_DOCUMENT_LIMITS.minGalleryImages) {
      this.error.set(TOO_FEW);
      return;
    }
    if (images.length > BLOCK_DOCUMENT_LIMITS.maxGalleryImages) {
      this.error.set(TOO_MANY);
      return;
    }
    this.finish({ type: 'gallery', images });
  }

  private finish(block: SelectedBlock): void {
    this.open.set(false);
    this.done.emit(block);
  }

  protected removeBlock(): void {
    this.open.set(false);
    this.remove.emit();
  }
}
