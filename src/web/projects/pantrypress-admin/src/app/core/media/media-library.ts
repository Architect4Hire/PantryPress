import { InjectionToken } from '@angular/core';
import type { ApiResult } from '../api/api-problem';

/** A photo in the site's library, as a picker lists it. */
export interface MediaItem {
  /** Its id, the lower-case GUID a post's photo block names. */
  readonly id: string;
  /** What the blogger called the file, to tell photos apart. */
  readonly name: string;
  readonly width: number;
  readonly height: number;
}

/**
 * The site's photo library, as the post editor's photo and gallery blocks pick from it (PP5.8, MED-003). It is a stand-in
 * until the media library exists (PP6): the app's own has no photos, so a picker says there are none yet and nothing is
 * pretended. PP6.6 and PP6.9 replace the factory with a client of the media routes; the development sandbox provides
 * sample photos so the blocks can be tried.
 */
export interface MediaLibrary {
  /** The site's photos, newest first. */
  list(siteSlug: string): Promise<ApiResult<readonly MediaItem[]>>;
}

export const MEDIA_LIBRARY = new InjectionToken<MediaLibrary>('MEDIA_LIBRARY', {
  providedIn: 'root',
  factory: () => ({
    list: () => Promise.resolve({ ok: true, status: 200, value: [] }),
  }),
});
