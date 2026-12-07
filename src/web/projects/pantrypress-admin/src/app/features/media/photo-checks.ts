import { MEDIA_LIMITS } from '../../core/media/media-client';
import { bytesInWords } from './photo-words';

/** A picked file the screen will not send, and why, in a sentence that ends the name's line. */
export interface PhotoRefusal {
  readonly name: string;
  readonly reason: string;
}

export interface PhotoChecks {
  readonly accepted: readonly File[];
  readonly refused: readonly PhotoRefusal[];
  /** Whether any was refused for want of room, so the screen offers deleting photos as the way on. */
  readonly full: boolean;
}

/** Reads a picked photo's size in pixels, or null when this browser cannot tell (a HEIC, or a file it cannot open). */
export type PixelReader = (file: File) => Promise<{ width: number; height: number } | null>;

export const TOO_MANY_PIXELS = `it's too large to use: a photo can be at most ${MEDIA_LIMITS.maxPhotoPixels / 1_000_000} megapixels, and ${MEDIA_LIMITS.maxPhotoSide.toLocaleString('en-US')} pixels on its longest side.`;

/**
 * What the screen can tell about picked photos before a byte is sent (PP6.9; MED-001, MED-005), as a courtesy - the server
 * checks everything again. Each is taken in the order picked while the site's storage has room for it beside what is
 * already being sent, so the first ones go and the rest are named as not fitting; and a JPEG, PNG, or WebP this browser can
 * open is refused when it has more pixels than a photo may (PP6.4's hand-off), since the server would refuse it for good
 * after the upload. A HEIC's size is left to the server: most browsers cannot open one.
 */
export async function checkPhotos(
  files: readonly File[],
  room: number | null,
  pixels: PixelReader,
): Promise<PhotoChecks> {
  const accepted: File[] = [];
  const refused: PhotoRefusal[] = [];
  let left = room;
  let full = false;
  for (const file of files) {
    if (left !== null && file.size > left) {
      full = true;
      refused.push({
        name: file.name,
        reason:
          left === 0
            ? "it won't fit: your photo storage is full."
            : `it won't fit: your photo storage has ${bytesInWords(left)} left.`,
      });
      continue;
    }
    const size = isReadable(file) ? await pixels(file) : null;
    if (
      size !== null &&
      (size.width * size.height > MEDIA_LIMITS.maxPhotoPixels ||
        Math.max(size.width, size.height) > MEDIA_LIMITS.maxPhotoSide)
    ) {
      refused.push({ name: file.name, reason: TOO_MANY_PIXELS });
      continue;
    }
    accepted.push(file);
    if (left !== null) {
      left -= file.size;
    }
  }
  return { accepted, refused, full };
}

function isReadable(file: File): boolean {
  return /\.(jpe?g|png|webp)$/i.test(file.name) || /^image\/(jpeg|png|webp)$/i.test(file.type);
}

/**
 * The browser's own reading of a picked photo's size: its image element, from a local address made for it and let go of
 * straight after. Nothing is sent anywhere. A file it cannot open answers null, and the server decides.
 */
export const browserPixels: PixelReader = (file) =>
  new Promise((resolve) => {
    const address = URL.createObjectURL(file);
    const image = new Image();
    const done = (size: { width: number; height: number } | null): void => {
      URL.revokeObjectURL(address);
      resolve(size);
    };
    image.onload = () => done({ width: image.naturalWidth, height: image.naturalHeight });
    image.onerror = () => done(null);
    image.src = address;
  });
