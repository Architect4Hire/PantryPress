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
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  PpButton,
  PpCheckbox,
  PpDialog,
  PpEmptyState,
  PpField,
  PpNotice,
  PpProgress,
  PpRadioGroup,
  type PpRadioOption,
  PpTextarea,
  PpToaster,
} from '@pantrypress/ui';
import { MEDIA_LIBRARY, type MediaItem } from '../../../core/media/media-library';
import { BLOCK_DOCUMENT_LIMITS, type BlockImage } from '../../../core/posts/block-document';
import type { SelectedBlock } from './block-editor-handle';

let nextPhotoDialog = 0;

type Library =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly items: readonly MediaItem[] }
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
 * Adding or changing a photo or a gallery (PP5.8, MED-003): photos are chosen from the site's library (a stand-in until
 * PP6, so in the app it has none yet and says so), and each gets this post's words for it - its alt text, which may be
 * left empty only for decoration, as the readiness check will warn (PP5.13). A gallery's photos are put in order with
 * Move up and Move down, never by dragging. Nothing changes in the post until the primary button is pressed.
 */
@Component({
  selector: 'ppa-photo-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    PpButton,
    PpCheckbox,
    PpDialog,
    PpEmptyState,
    PpField,
    PpNotice,
    PpProgress,
    PpRadioGroup,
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
                heading="No photos yet"
                description="Your photo library is on its way. Once it's here, you'll choose photos from it."
                [level]="3"
              />
            } @else if (kind() === 'image') {
              <pp-radio-group
                legend="Photo"
                [options]="photoOptions()"
                [formControl]="chosen"
                [error]="error() ?? undefined"
              />
            } @else {
              <fieldset class="choose">
                <legend class="legend">Photos in your library</legend>
                @for (item of items(); track item.id) {
                  <pp-checkbox
                    [label]="item.name"
                    [hint]="size(item)"
                    [checked]="isChosen(item.id)"
                    (checkedChange)="toggle(item.id, $event)"
                  />
                }
              </fieldset>
              @if (error(); as error) {
                <pp-notice tone="danger" announce>
                  <p class="text">{{ error }}</p>
                </pp-notice>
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
                      [label]="'Description of ' + nameOf(row.mediaId)"
                      [hint]="altHint"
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

  readonly done = output<SelectedBlock>();
  readonly remove = output<void>();

  private readonly media = inject(MEDIA_LIBRARY);
  private readonly toaster = inject(PpToaster);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly idPrefix = `ppa-photo-${++nextPhotoDialog}`;

  protected readonly altHint = ALT_HINT;
  protected readonly maxAlt = BLOCK_DOCUMENT_LIMITS.maxAltLength;
  protected readonly library = signal<Library>({ kind: 'loading' });
  protected readonly rows = signal<readonly Row[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly chosen = new FormControl<string | null>(null);

  protected readonly items = computed(() => {
    const library = this.library();
    return library.kind === 'ready' ? library.items : [];
  });
  protected readonly heading = computed(() =>
    this.kind() === 'image'
      ? this.current()
        ? 'Edit photo'
        : 'Add a photo'
      : this.current()
        ? 'Edit gallery'
        : 'Add a gallery',
  );
  protected readonly photoOptions = computed<readonly PpRadioOption<string>[]>(() =>
    this.items().map((item) => ({ value: item.id, label: item.name, hint: this.size(item) })),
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
        const alt = this.rows()[0]?.alt.value ?? '';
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
      this.library.set({ kind: 'ready', items: [] });
      return;
    }
    const result = await this.media.list(slug);
    this.library.set(result.ok ? { kind: 'ready', items: result.value } : { kind: 'failed' });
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
      this.rows.set([...rows, { mediaId, alt: new FormControl('', { nonNullable: true }) }]);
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
