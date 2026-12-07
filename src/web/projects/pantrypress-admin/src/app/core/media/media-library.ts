import { inject, InjectionToken } from '@angular/core';
import type { ApiResult } from '../api/api-problem';
import { MediaClient } from './media-client';

/** A photo in the site's library, as a picker lists it: only photos a post may use, which are ready. */
export interface MediaItem {
  /** Its id, the lower-case GUID a post's photo block names. */
  readonly id: string;
  /** What the blogger called the file, to tell photos apart. */
  readonly name: string;
  readonly width: number;
  readonly height: number;
  /** The photo's own words for what it shows (PP6.6), offered as a post's words when it is chosen; none when it has none. */
  readonly altText?: string | null;
  /** Where its picture is (PP6.9a); none where there is no picture to show, as in the sandbox. */
  readonly previewUrl?: string | null;
}

/** A page of the picker's photos, newest first; `nextCursor` is null on the last. */
export interface MediaItemPage {
  readonly items: readonly MediaItem[];
  readonly nextCursor: string | null;
}

/**
 * The site's photo library, as the post editor's photo and gallery blocks and a post's featured and pinnable images pick
 * from it (PP5.8, PP6.9, MED-003): the site's ready photos, newest first, a page at a time. The app's own reads the media
 * routes (`MediaClient`); the development sandbox provides sample photos so the blocks can be tried.
 */
export interface MediaLibrary {
  /** A page of the site's ready photos; `cursor` is the page before's `nextCursor`, none for the first. */
  list(siteSlug: string, cursor?: string | null): Promise<ApiResult<MediaItemPage>>;
}

/** How many photos a page of the picker holds. */
export const PICKER_PAGE = 48;

export const MEDIA_LIBRARY = new InjectionToken<MediaLibrary>('MEDIA_LIBRARY', {
  providedIn: 'root',
  factory: () => {
    const media = inject(MediaClient);
    return {
      list: async (siteSlug, cursor) => {
        const result = await media.list(siteSlug, {
          status: 'ready',
          limit: PICKER_PAGE,
          ...(cursor ? { cursor } : {}),
        });
        if (!result.ok) {
          return result;
        }
        return {
          ok: true,
          status: result.status,
          value: {
            // A ready photo always has its size; one answered without is not a photo a post can show, so it is left out, as
            // is one that could not be prepared for readers (`not-prepared`): a post would show them nothing.
            items: result.value.items.flatMap((photo) =>
              photo.width === null || photo.height === null || photo.problem !== null
                ? []
                : [
                    {
                      id: photo.id,
                      name: photo.fileName,
                      width: photo.width,
                      height: photo.height,
                      altText: photo.altText,
                      previewUrl: media.previewUrl(siteSlug, photo.id),
                    },
                  ],
            ),
            nextCursor: result.value.nextCursor,
          },
        };
      },
    };
  },
});
