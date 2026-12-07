import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  forwardRef,
  inject,
  Injector,
  input,
  signal,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { PpButton, PpField, PpTextarea, PpToaster } from '@pantrypress/ui';
import { MediaClient } from '../../core/media/media-client';
import { BLOCK_DOCUMENT_LIMITS } from '../../core/posts/block-document';
import type { PostImage } from '../../core/posts/posts-client';
import type { SelectedBlock } from './editor/block-editor-handle';
import { PhotoDialog } from './editor/photo-dialog';

let nextImagePick = 0;

/** Which of a post's own images this is (PP6.1b): each has its own words, and its own purpose. */
export type PostImageKind = 'featured' | 'pinnable';

const WORDS: Readonly<
  Record<
    PostImageKind,
    { label: string; choose: string; heading: string; hint: string; box: string }
  >
> = {
  featured: {
    label: 'Featured image',
    choose: 'Choose featured image',
    heading: 'Choose the featured image',
    hint: "The photo at the top of the post and beside it in lists. Say what it shows, for people who can't see it.",
    box: 'Description of the featured image',
  },
  pinnable: {
    label: 'Pinterest image',
    choose: 'Choose Pinterest image',
    heading: 'Choose the Pinterest image',
    hint: 'The photo people save to Pinterest from this post. These words are what Pinterest shows with it.',
    box: 'What Pinterest shows',
  },
};

/**
 * A post's featured or Pinterest image (POST-004, PP6.1b, PP6.9) as a form control: a photo from the site's library, chosen
 * in the photo dialog, shown with its picture, and this post's words for it in a box beside - the featured image's say
 * what it shows; the Pinterest image's are what Pinterest shows. Change and Remove are buttons; nothing is dragged. Its
 * value is the `{ mediaId, alt }` a save sends back, or null; the editor's form autosaves it like any field. The box, or
 * the choose button when there is no photo, carries `data-field`, so the publish panel's "Show me" finds it.
 */
@Component({
  selector: 'ppa-post-image-pick',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PhotoDialog, PpButton, PpField, PpTextarea],
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => PostImagePick), multi: true },
  ],
  template: `
    <div class="pick">
      <h3 class="label">{{ words().label }}</h3>
      @if (value(); as image) {
        <div class="chosen">
          <span class="picture" aria-hidden="true">
            @if (previewUrl(); as src) {
              <img
                [src]="src"
                alt=""
                loading="lazy"
                decoding="async"
                (error)="pictureFailed.set(true)"
              />
            }
          </span>
          @if (pictureFailed()) {
            <p class="note">The picture can't be shown just now. The photo is still chosen.</p>
          }
          <pp-field
            [label]="words().box"
            [hint]="words().hint"
            [error]="error() ?? undefined"
            optional
          >
            <textarea
              pp-textarea
              rows="2"
              [attr.data-field]="field()"
              [value]="image.alt"
              [readonly]="locked()"
              [attr.maxlength]="maxAlt"
              (input)="typed($event)"
              (blur)="touched()"
            ></textarea>
          </pp-field>
          @if (!locked()) {
            <div class="actions">
              <button pp-button size="sm" (click)="dialogOpen.set(true)">Change photo</button>
              <button
                pp-button
                size="sm"
                variant="quiet"
                [attr.aria-label]="'Remove ' + words().label.toLowerCase()"
                (click)="clear()"
              >
                Remove
              </button>
            </div>
          }
        </div>
      } @else {
        <p class="note">{{ words().hint }}</p>
        @if (error(); as error) {
          <p class="error" [id]="errorId">{{ error }}</p>
        }
        <button
          pp-button
          size="sm"
          [attr.data-field]="field()"
          [disabled]="locked()"
          [attr.aria-describedby]="error() ? errorId : null"
          (click)="dialogOpen.set(true)"
        >
          {{ words().choose }}
        </button>
      }
    </div>
    <ppa-photo-dialog
      [(open)]="dialogOpen"
      kind="image"
      [current]="current()"
      [siteSlug]="siteSlug()"
      [imageHeading]="words().heading"
      [wordsLabel]="words().box"
      [wordsHint]="words().hint"
      [offerOwnWords]="kind() === 'featured'"
      (done)="chosen($event)"
      (remove)="clear()"
    />
  `,
  styles: `
    .pick,
    .chosen {
      display: grid;
      gap: var(--space-2);
    }
    .label {
      margin: 0;
      font-size: var(--text-1);
      font-weight: 600;
    }
    .note,
    .error {
      margin: 0;
      color: var(--muted);
    }
    .error {
      color: var(--danger-text);
    }
    .picture {
      display: block;
      inline-size: 10rem;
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
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
    }
  `,
})
export class PostImagePick implements ControlValueAccessor {
  readonly kind = input.required<PostImageKind>();
  readonly siteSlug = input<string | null>(null);
  /** A refusal of this image, from a save or the readiness check, in the server's words. */
  readonly error = input<string | null>(null);
  readonly readonly = input(false);

  private readonly media = inject(MediaClient);
  private readonly toaster = inject(PpToaster);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly errorId = `ppa-image-pick-${++nextImagePick}-error`;
  protected readonly maxAlt = BLOCK_DOCUMENT_LIMITS.maxAltLength;
  protected readonly value = signal<PostImage | null>(null);
  protected readonly disabled = signal(false);
  protected readonly dialogOpen = signal(false);
  protected readonly pictureFailed = signal(false);

  protected readonly words = computed(() => WORDS[this.kind()]);
  protected readonly field = computed(() =>
    this.kind() === 'featured' ? 'featuredImage' : 'pinnableImage',
  );
  protected readonly locked = computed(() => this.readonly() || this.disabled());
  protected readonly current = computed<SelectedBlock | null>(() => {
    const image = this.value();
    return image === null ? null : { type: 'image', image };
  });
  protected readonly previewUrl = computed(() => {
    const image = this.value();
    const slug = this.siteSlug();
    return image === null || slug === null || this.pictureFailed()
      ? null
      : this.media.previewUrl(slug, image.mediaId);
  });

  private onChange: (value: PostImage | null) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  writeValue(value: PostImage | null): void {
    if (value?.mediaId !== this.value()?.mediaId) {
      this.pictureFailed.set(false);
    }
    this.value.set(value ?? null);
  }

  registerOnChange(fn: (value: PostImage | null) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(disabled: boolean): void {
    this.disabled.set(disabled);
  }

  protected typed(event: Event): void {
    const image = this.value();
    if (image !== null) {
      this.set({ mediaId: image.mediaId, alt: (event.target as HTMLTextAreaElement).value });
    }
  }

  protected touched(): void {
    this.onTouched();
  }

  protected chosen(block: SelectedBlock): void {
    if (block.type === 'image') {
      this.pictureFailed.set(false);
      this.set(block.image);
      this.toaster.announce(`${this.words().label} chosen.`);
    }
  }

  /** The photo and its buttons go: focus waits on the choose button that takes their place. */
  protected clear(): void {
    this.set(null);
    this.toaster.announce(`${this.words().label} removed.`);
    afterNextRender(
      () => this.host.nativeElement.querySelector<HTMLElement>('button[data-field]')?.focus(),
      { injector: this.injector },
    );
  }

  private set(value: PostImage | null): void {
    this.value.set(value);
    this.onChange(value);
    this.onTouched();
  }
}
