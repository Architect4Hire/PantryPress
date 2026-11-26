/**
 * The food photographs the account screens show (decision 13: CreatorPantry's, owned by the same owner, copied as image
 * files only; see `public/images/food/PROVENANCE.md`). No photo shows a person. Each was built at three widths in AVIF
 * and WebP, and as one JPEG for a browser that takes neither; every one is a 2:3 portrait.
 */
export const AUTH_PHOTO_IDS = [3, 4, 10, 12] as const;

export type AuthPhotoId = (typeof AUTH_PHOTO_IDS)[number];

/** The widths built, smallest first. */
const WIDTHS = [640, 1080, 1600] as const;

/** The JPEG's width, and the intrinsic size the `<img>` declares. */
const FALLBACK_WIDTH = 640;

/** One photo's renditions, ready for a `<picture>`. */
export interface AuthPhoto {
  readonly id: AuthPhotoId;
  readonly avif: string;
  readonly webp: string;
  readonly jpeg: string;
  readonly width: number;
  readonly height: number;
}

function srcset(id: AuthPhotoId, format: 'avif' | 'webp'): string {
  return WIDTHS.map((width) => `/images/food/photo-${id}-${width}.${format} ${width}w`).join(', ');
}

export function authPhoto(id: AuthPhotoId): AuthPhoto {
  return {
    id,
    avif: srcset(id, 'avif'),
    webp: srcset(id, 'webp'),
    jpeg: `/images/food/photo-${id}-${FALLBACK_WIDTH}.jpg`,
    width: FALLBACK_WIDTH,
    height: (FALLBACK_WIDTH * 3) / 2,
  };
}
