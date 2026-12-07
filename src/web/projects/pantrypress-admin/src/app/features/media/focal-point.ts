import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { MEDIA_LIMITS } from '../../core/media/media-client';

let nextFocalPoint = 0;

/** A focal point in thousandths across from the left and down from the top, as the server keeps it. */
export interface FocalPoint {
  readonly x: number;
  readonly y: number;
}

/** A position in thousandths as the sliders say it: "33% from the left". */
export function percentOf(thousandths: number): number {
  return Math.round(thousandths / 10);
}

/**
 * Where a photo's subject is (MED-003, PP6.9): what a crop keeps in view, such as the pin. Two sliders - across and down,
 * each in whole percent - are the way to set it, by keyboard or by hand; a click or tap on the picture moves the point
 * there too, as an extra, never the only way and never a drag. The point is drawn on the picture as a ring, which is
 * decoration: the sliders say where it is. The picture is the photo's preview; without one, the sliders still work.
 */
@Component({
  selector: 'ppa-focal-point',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="frame">
      @if (src(); as src) {
        <!-- eslint-disable-next-line @angular-eslint/template/click-events-have-key-events, @angular-eslint/template/interactive-supports-focus -- the sliders below are the keyboard's way to the same thing -->
        <div class="picture" [class.locked]="disabled()" (click)="pick($event)">
          <img [src]="src" [alt]="alt()" (error)="pictureFailed.emit()" />
          @if (crop(); as crop) {
            <span
              class="crop"
              aria-hidden="true"
              [style.left.%]="crop.left"
              [style.top.%]="crop.top"
              [style.width.%]="crop.width"
              [style.height.%]="crop.height"
            ></span>
          }
          <span
            class="ring"
            aria-hidden="true"
            [style.left.%]="value().x / 10"
            [style.top.%]="value().y / 10"
          ></span>
        </div>
      }
      @if (src() && crop()) {
        <p class="note">
          The dashed frame is the tall crop Pinterest gets, kept around the subject.
        </p>
      }
      <div class="sliders">
        <label class="slider">
          <span class="label">Across</span>
          <input
            type="range"
            min="0"
            max="100"
            step="1"
            [id]="idPrefix + '-x'"
            [value]="percentOf(value().x)"
            [disabled]="disabled()"
            [attr.aria-valuetext]="percentOf(value().x) + '% from the left'"
            (input)="slide('x', $event)"
          />
          <span class="value" aria-hidden="true">{{ percentOf(value().x) }}%</span>
        </label>
        <label class="slider">
          <span class="label">Down</span>
          <input
            type="range"
            min="0"
            max="100"
            step="1"
            [id]="idPrefix + '-y'"
            [value]="percentOf(value().y)"
            [disabled]="disabled()"
            [attr.aria-valuetext]="percentOf(value().y) + '% from the top'"
            (input)="slide('y', $event)"
          />
          <span class="value" aria-hidden="true">{{ percentOf(value().y) }}%</span>
        </label>
      </div>
    </div>
  `,
  styles: `
    .frame {
      display: grid;
      gap: var(--space-3);
    }
    .picture {
      position: relative;
      justify-self: start;
      max-inline-size: 100%;
      overflow: hidden;
      border-radius: var(--r);
      background: var(--surface-2);
      cursor: crosshair;
    }
    .picture.locked {
      cursor: default;
    }
    .picture img {
      display: block;
      max-inline-size: 100%;
      max-block-size: 24rem;
      block-size: auto;
    }
    .crop {
      position: absolute;
      box-sizing: border-box;
      border: 2px dashed var(--surface);
      outline: 1px solid var(--ink);
      box-shadow: 0 0 0 100vmax var(--overlay);
      pointer-events: none;
    }
    .note {
      margin: 0;
      color: var(--muted);
    }
    .ring {
      position: absolute;
      inline-size: 2rem;
      block-size: 2rem;
      border: 3px solid var(--surface);
      border-radius: 50%;
      box-shadow:
        0 0 0 2px var(--ink),
        inset 0 0 0 2px var(--ink);
      transform: translate(-50%, -50%);
      pointer-events: none;
    }
    .sliders {
      display: grid;
      gap: var(--space-2);
    }
    .slider {
      display: grid;
      grid-template-columns: 4rem 1fr 3rem;
      align-items: center;
      gap: var(--space-2);
    }
    .label {
      font-weight: 600;
    }
    .slider input {
      inline-size: 100%;
      min-block-size: var(--target-h);
      margin: 0;
      accent-color: var(--accent);
    }
    .value {
      color: var(--muted);
      font-variant-numeric: tabular-nums;
      text-align: end;
    }
  `,
})
export class FocalPointControl {
  /** The photo's preview, or none when there is no picture to show. */
  readonly src = input<string | null>(null);
  /** The picture's words for someone who cannot see it. */
  readonly alt = input('');
  readonly x = input.required<number>();
  readonly y = input.required<number>();
  readonly disabled = input(false);
  /** The photo's size as it is seen, so the pin's crop can be drawn; none until the photo is ready. */
  readonly size = input<{ width: number; height: number } | null>(null);

  readonly pointChange = output<FocalPoint>();
  readonly pictureFailed = output<void>();

  protected readonly idPrefix = `ppa-focal-${++nextFocalPoint}`;
  protected readonly percentOf = percentOf;
  /** The point as last moved here, until the parent's inputs catch up with it. */
  private readonly moved = signal<FocalPoint | null>(null);
  protected readonly value = computed<FocalPoint>(() => {
    const moved = this.moved();
    const given = { x: this.x(), y: this.y() };
    return moved !== null && (moved.x !== given.x || moved.y !== given.y) ? moved : given;
  });

  /** The pin's 2:3 crop around the point, in percent of the picture, as the server makes it (PP6.5). */
  protected readonly crop = computed(() => {
    const size = this.size();
    if (size === null || size.width <= 0 || size.height <= 0) {
      return null;
    }
    const box = pinCrop(size.width, size.height, this.value().x, this.value().y);
    return {
      left: (box.left / size.width) * 100,
      top: (box.top / size.height) * 100,
      width: (box.width / size.width) * 100,
      height: (box.height / size.height) * 100,
    };
  });

  protected slide(axis: 'x' | 'y', event: Event): void {
    const percent = Number((event.target as HTMLInputElement).value);
    const thousandths = clamp(Math.round(percent * 10));
    this.move(
      axis === 'x' ? { ...this.value(), x: thousandths } : { ...this.value(), y: thousandths },
    );
  }

  /** A click or tap on the picture: the point goes where it landed. */
  protected pick(event: MouseEvent): void {
    if (this.disabled()) {
      return;
    }
    const box = (event.currentTarget as HTMLElement).getBoundingClientRect();
    if (box.width === 0 || box.height === 0) {
      return;
    }
    this.move({
      x: clamp(Math.round(((event.clientX - box.left) / box.width) * MEDIA_LIMITS.focalScale)),
      y: clamp(Math.round(((event.clientY - box.top) / box.height) * MEDIA_LIMITS.focalScale)),
    });
  }

  private move(point: FocalPoint): void {
    this.moved.set(point);
    this.pointChange.emit(point);
  }
}

function clamp(thousandths: number): number {
  return Math.min(MEDIA_LIMITS.focalScale, Math.max(0, thousandths));
}

/**
 * The region a photo's pin is cropped from (`MediaDerivatives.PinCrop`, PP6.5), in pixels of the photo as it is seen: the
 * largest two-by-three region there is, around the focal point and pushed back inside the photo. Whole numbers, as the
 * server's are, so what is drawn is what is made.
 */
export function pinCrop(
  width: number,
  height: number,
  focalX: number,
  focalY: number,
): { left: number; top: number; width: number; height: number } {
  let cropWidth: number;
  let cropHeight: number;
  if (width * 1500 > height * 1000) {
    cropHeight = height;
    cropWidth = Math.max(1, Math.floor((height * 1000) / 1500));
  } else {
    cropHeight = Math.max(1, Math.min(height, Math.floor((width * 1500) / 1000)));
    cropWidth = width;
  }
  const offset = (focal: number, size: number, length: number) =>
    Math.min(
      size - length,
      Math.max(0, Math.floor((focal * size) / MEDIA_LIMITS.focalScale) - Math.floor(length / 2)),
    );
  return {
    left: offset(focalX, width, cropWidth),
    top: offset(focalY, height, cropHeight),
    width: cropWidth,
    height: cropHeight,
  };
}
