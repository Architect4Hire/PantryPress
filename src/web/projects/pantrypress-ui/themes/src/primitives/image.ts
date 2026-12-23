import {
  booleanAttribute,
  ChangeDetectionStrategy,
  Component,
  computed,
  input,
  ViewEncapsulation,
} from '@angular/core';

/** One format's files of a photo (page data's `ImageSource`, PP7.2b). */
export interface PprImageSource {
  readonly format: 'avif' | 'webp' | 'jpeg';
  readonly srcset: string;
}

/** A photo as page data carries it (page data's `Image`, PP7.2b): the site's spec holds the two together. */
export interface PprImageData {
  readonly alt: string;
  readonly width: number;
  readonly height: number;
  readonly src: string;
  readonly sources: readonly PprImageSource[];
}

const PREFERRED: readonly PprImageSource['format'][] = ['avif', 'webp'];

/**
 * A responsive photo (PP7.4a, RND-006): `<picture>` with AVIF, then WebP, then the JPEG on the `<img>`, its width and
 * height always written so nothing moves as it loads. `sizes` is the caller's, because only the layout knows the column.
 * Lazy unless it is the page's largest photo (`priority`), which loads first. Empty words are decoration (`alt=""`).
 */
@Component({
  selector: 'ppr-image',
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  host: { class: 'ppr-image' },
  template: `
    <picture>
      @for (source of preferred(); track source.format) {
        <source
          [attr.type]="'image/' + source.format"
          [attr.srcset]="source.srcset"
          [attr.sizes]="sizes()"
        />
      }
      <img
        [attr.src]="image().src"
        [attr.srcset]="jpeg()"
        [attr.sizes]="jpeg() ? sizes() : null"
        [attr.width]="image().width"
        [attr.height]="image().height"
        [attr.alt]="image().alt"
        [attr.loading]="priority() ? null : 'lazy'"
        [attr.fetchpriority]="priority() ? 'high' : null"
      />
    </picture>
  `,
})
export class PprImage {
  readonly image = input.required<PprImageData>();
  readonly sizes = input.required<string>();
  readonly priority = input(false, { transform: booleanAttribute });

  protected readonly preferred = computed(() =>
    PREFERRED.flatMap((format) => this.image().sources.filter((s) => s.format === format)),
  );
  protected readonly jpeg = computed(
    () => this.image().sources.find((s) => s.format === 'jpeg')?.srcset ?? null,
  );
}
