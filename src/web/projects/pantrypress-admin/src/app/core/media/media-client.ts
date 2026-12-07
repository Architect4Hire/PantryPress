import { inject, Injectable } from '@angular/core';
import { ApiClient, ApiUploadOptions } from '../api/api-client';
import { API_BASE } from '../api/api-constants';
import { apiPath } from '../api/api-path';
import {
  ApiProblem,
  ApiResult,
  isRecord,
  UNEXPECTED_CODE,
  UNEXPECTED_TITLE,
} from '../api/api-problem';

/** How far an uploaded photo has come (PP6.1), as the API spells it. Only `ready` may be used in a post. */
export type MediaStatus = 'staged' | 'accepted' | 'ready' | 'rejected';

/** What a photo's own bytes were found to be (PP6.2). */
export type MediaType = 'jpeg' | 'png' | 'webp' | 'heic';

/**
 * What went wrong with a photo, when something did (PP6.6): why it was refused, or `not-prepared` for a ready one that could
 * not be prepared for readers. A photo stuck being checked or prepared has none.
 */
export type MediaPhotoProblem =
  'unsafe' | 'not-checked' | 'unreadable' | 'too-large' | 'not-prepared';

/** A photo of the site's library (`MediaPhoto`, PP6.6). Never its hash, nor where a file is kept. */
export interface MediaPhoto {
  readonly id: string;
  readonly fileName: string;
  readonly type: MediaType;
  readonly sizeBytes: number;
  readonly status: MediaStatus;
  /** When it was uploaded (UTC ISO 8601). */
  readonly createdAt: string;
  readonly problem: MediaPhotoProblem | null;
  /** Known once it is ready. */
  readonly width: number | null;
  readonly height: number | null;
  readonly altText: string | null;
  readonly caption: string | null;
  readonly credit: string | null;
  /** Its subject, in thousandths across from the left and down from the top: 0 to 1000. */
  readonly focalX: number;
  readonly focalY: number;
  /** Who uploaded it; null when no person did or their account is gone. */
  readonly uploaderId: string | null;
  readonly updatedAt: string;
  /** The blogger's own version, sent back with the next change; the photo's processing never moves it. */
  readonly version: string;
}

export interface MediaPhotoPage {
  readonly items: readonly MediaPhoto[];
  readonly nextCursor: string | null;
}

/** How much of its photo storage the site uses, in bytes (PP6.8). Used may be past the limit after a smaller one. */
export interface MediaStorageUsage {
  readonly usedBytes: number;
  readonly limitBytes: number;
}

/** A photo just uploaded (`MediaUploaded`, PP6.2): staged, to be checked before anything may use it. */
export interface MediaUploaded {
  readonly id: string;
  readonly fileName: string;
  readonly type: MediaType;
  readonly sizeBytes: number;
  readonly status: MediaStatus;
  readonly createdAt: string;
}

/** A photo's words and focal point, all sent back as read: a word left out or empty is cleared (PP6.6). */
export interface MediaPhotoChange {
  readonly version: string;
  readonly altText: string | null;
  readonly caption: string | null;
  readonly credit: string | null;
  readonly focalX: number;
  readonly focalY: number;
}

/** Where in a post a photo is used (`PhotoUsePlace`, PP6.6). */
export type PhotoUsePlace = 'featured-image' | 'pinnable-image' | 'body' | 'published';

/**
 * A post that still uses a photo, as a refused delete lists it (`PhotoUse`, PP6.6). `id` and `title` are both null for a post
 * the caller may not open (an Author's view of someone else's).
 */
export interface PhotoUse {
  readonly kind: 'post';
  readonly id: string | null;
  readonly title: string | null;
  readonly inTrash: boolean;
  readonly places: readonly PhotoUsePlace[];
}

/** What the list is asked for; only what is given is sent. */
export interface MediaListQuery {
  readonly limit?: number;
  readonly cursor?: string;
  readonly status?: MediaStatus;
  readonly mine?: boolean;
}

/** The sizes and limits the server holds (`MediaLimits`), so a box or a check never offers more than it takes. */
export const MEDIA_LIMITS = {
  maxUploadBytes: 20 * 1024 * 1024,
  maxPhotoPixels: 50_000_000,
  maxPhotoSide: 20_000,
  maxAltTextLength: 500,
  maxCaptionLength: 500,
  maxCreditLength: 200,
  focalScale: 1000,
  maxPageSize: 100,
} as const;

/** The refusal of a delete while a post still uses the photo (PP6.6); its `uses` say where. */
export const PHOTO_IN_USE_CODE = 'photo-in-use';

const STATUSES: readonly string[] = [
  'staged',
  'accepted',
  'ready',
  'rejected',
] satisfies MediaStatus[];
const TYPES: readonly string[] = ['jpeg', 'png', 'webp', 'heic'] satisfies MediaType[];
const PROBLEMS: readonly string[] = [
  'unsafe',
  'not-checked',
  'unreadable',
  'too-large',
  'not-prepared',
] satisfies MediaPhotoProblem[];
const PLACES: readonly string[] = [
  'featured-image',
  'pinnable-image',
  'body',
  'published',
] satisfies PhotoUsePlace[];

/**
 * The site's photo library over the BFF (PP6.6, PP6.8, PP6.9a), one typed method per route, each answer checked field by
 * field. The site is the route's `{siteSlug}` alone. A photo's picture is not read here: `previewUrl` is the address an
 * `<img>` asks the gateway for, with the session cookie the browser sends itself.
 */
@Injectable({ providedIn: 'root' })
export class MediaClient {
  private readonly api = inject(ApiClient);

  /** A page of the site's photos, newest first; only the options given are sent. */
  async list(slug: string, options: MediaListQuery = {}): Promise<ApiResult<MediaPhotoPage>> {
    const query: Record<string, string | number | boolean> = {};
    if (Number.isInteger(options.limit)) {
      query['limit'] = options.limit as number;
    }
    if (typeof options.cursor === 'string' && options.cursor !== '') {
      query['cursor'] = options.cursor;
    }
    if (options.status !== undefined) {
      query['status'] = options.status;
    }
    if (options.mine === true) {
      query['mine'] = true;
    }
    return read(await this.api.get<unknown>(apiPath`sites/${slug}/media`, { query }), readPage);
  }

  /** One photo, with the version to send back with the next change. 404 `photo-not-found` for any id not this site's. */
  async get(slug: string, id: string): Promise<ApiResult<MediaPhoto>> {
    return read(await this.api.get<unknown>(apiPath`sites/${slug}/media/${id}`), readPhoto);
  }

  /** How much of its photo storage the site uses. */
  async storage(slug: string): Promise<ApiResult<MediaStorageUsage>> {
    return read(await this.api.get<unknown>(apiPath`sites/${slug}/media/storage`), readStorage);
  }

  /**
   * Saves a photo's words and focal point if it is still `change.version`. `idempotencyKey` is one per save, sent again
   * only when that save is sent again.
   */
  async update(
    slug: string,
    id: string,
    change: MediaPhotoChange,
    idempotencyKey: string,
  ): Promise<ApiResult<MediaPhoto>> {
    return read(
      await this.api.put<unknown>(apiPath`sites/${slug}/media/${id}`, {
        body: change,
        idempotencyKey,
      }),
      readPhoto,
    );
  }

  /** Deletes a photo no post uses; a 409 `photo-in-use` carries where it is used (`usesOf`). */
  async delete(slug: string, id: string, idempotencyKey: string): Promise<ApiResult<void>> {
    const result = await this.api.delete<unknown>(apiPath`sites/${slug}/media/${id}`, {
      idempotencyKey,
    });
    return result.ok ? { ok: true, status: result.status, value: undefined } : result;
  }

  /**
   * Uploads one file as a new photo of the site, made by the caller. Not safe to repeat - every upload that lands is another
   * photo - so nothing here sends it twice but the gateway's own antiforgery refusal, which reads no byte.
   */
  async upload(
    slug: string,
    file: File,
    options: Pick<ApiUploadOptions, 'onProgress' | 'signal'> = {},
  ): Promise<ApiResult<MediaUploaded>> {
    return read(
      await this.api.upload<unknown>(apiPath`sites/${slug}/media`, file, {
        ...options,
        query: { fileName: file.name },
      }),
      readUploaded,
    );
  }

  /**
   * Where the photo's picture is (PP6.9a): a same-origin address under the admin API for an `<img>`, which the gateway
   * answers with the session the browser already holds. Only a ready photo with its files made has one; anything else is
   * answered 404, which an image shows as not loading.
   */
  previewUrl(slug: string, id: string): string {
    return `${API_BASE}/${apiPath`sites/${slug}/media/${id}/preview`}`;
  }
}

/** The posts a refused delete says still use the photo, read field by field; null when the answer carries none. */
export function usesOf(problem: ApiProblem): readonly PhotoUse[] | null {
  const value = problem.extensions?.['uses'];
  if (problem.code !== PHOTO_IN_USE_CODE || !Array.isArray(value)) {
    return null;
  }
  const uses: PhotoUse[] = [];
  for (const item of value) {
    const use = readUse(item);
    if (use === null) {
      return null;
    }
    uses.push(use);
  }
  return uses;
}

const UNREADABLE = <T>(status: number): ApiResult<T> => ({
  ok: false,
  problem: { status, code: UNEXPECTED_CODE, title: UNEXPECTED_TITLE },
});

function read<T>(result: ApiResult<unknown>, reader: (body: unknown) => T | null): ApiResult<T> {
  if (!result.ok) {
    return result;
  }
  const value = reader(result.value);
  return value === null ? UNREADABLE(result.status) : { ok: true, status: result.status, value };
}

// ---- Readers: each answer is checked field by field, and anything else is not one. ----

const isText = (value: unknown): value is string => typeof value === 'string';
const isTextOrNull = (value: unknown): value is string | null => value === null || isText(value);
const isWhole = (value: unknown): value is number =>
  typeof value === 'number' && Number.isInteger(value) && value >= 0;
const isWholeOrNull = (value: unknown): value is number | null => value === null || isWhole(value);
const isFocal = (value: unknown): value is number =>
  isWhole(value) && value <= MEDIA_LIMITS.focalScale;
// The API writes UTC ISO 8601 with an offset (api-contract.md); anything a Date cannot read is not one.
const isTimestamp = (value: unknown): value is string =>
  typeof value === 'string' &&
  /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/.test(value) &&
  !Number.isNaN(Date.parse(value));
const isId = (value: unknown): value is string =>
  typeof value === 'string' &&
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value);

export function readPhoto(value: unknown): MediaPhoto | null {
  if (
    !isRecord(value) ||
    !isId(value['id']) ||
    !isText(value['fileName']) ||
    !isText(value['type']) ||
    !TYPES.includes(value['type']) ||
    !isWhole(value['sizeBytes']) ||
    !isText(value['status']) ||
    !STATUSES.includes(value['status']) ||
    !isTimestamp(value['createdAt']) ||
    !(
      value['problem'] === null ||
      (isText(value['problem']) && PROBLEMS.includes(value['problem']))
    ) ||
    !isWholeOrNull(value['width']) ||
    !isWholeOrNull(value['height']) ||
    !isTextOrNull(value['altText']) ||
    !isTextOrNull(value['caption']) ||
    !isTextOrNull(value['credit']) ||
    !isFocal(value['focalX']) ||
    !isFocal(value['focalY']) ||
    !(value['uploaderId'] === null || isId(value['uploaderId'])) ||
    !isTimestamp(value['updatedAt']) ||
    !isText(value['version']) ||
    value['version'] === ''
  ) {
    return null;
  }
  return {
    id: value['id'],
    fileName: value['fileName'],
    type: value['type'] as MediaType,
    sizeBytes: value['sizeBytes'],
    status: value['status'] as MediaStatus,
    createdAt: value['createdAt'],
    problem: value['problem'] as MediaPhotoProblem | null,
    width: value['width'],
    height: value['height'],
    altText: value['altText'],
    caption: value['caption'],
    credit: value['credit'],
    focalX: value['focalX'],
    focalY: value['focalY'],
    uploaderId: value['uploaderId'],
    updatedAt: value['updatedAt'],
    version: value['version'],
  };
}

function readPage(value: unknown): MediaPhotoPage | null {
  if (!isRecord(value) || !Array.isArray(value['items']) || !isTextOrNull(value['nextCursor'])) {
    return null;
  }
  const items: MediaPhoto[] = [];
  for (const item of value['items'] as unknown[]) {
    const photo = readPhoto(item);
    if (photo === null) {
      return null;
    }
    items.push(photo);
  }
  return { items, nextCursor: value['nextCursor'] };
}

function readStorage(value: unknown): MediaStorageUsage | null {
  return isRecord(value) && isWhole(value['usedBytes']) && isWhole(value['limitBytes'])
    ? { usedBytes: value['usedBytes'], limitBytes: value['limitBytes'] }
    : null;
}

function readUploaded(value: unknown): MediaUploaded | null {
  if (
    !isRecord(value) ||
    !isId(value['id']) ||
    !isText(value['fileName']) ||
    !isText(value['type']) ||
    !TYPES.includes(value['type']) ||
    !isWhole(value['sizeBytes']) ||
    !isText(value['status']) ||
    !STATUSES.includes(value['status']) ||
    !isTimestamp(value['createdAt'])
  ) {
    return null;
  }
  return {
    id: value['id'],
    fileName: value['fileName'],
    type: value['type'] as MediaType,
    sizeBytes: value['sizeBytes'],
    status: value['status'] as MediaStatus,
    createdAt: value['createdAt'],
  };
}

function readUse(value: unknown): PhotoUse | null {
  if (
    !isRecord(value) ||
    value['kind'] !== 'post' ||
    !(value['id'] === null || isId(value['id'])) ||
    !isTextOrNull(value['title']) ||
    typeof value['inTrash'] !== 'boolean' ||
    !Array.isArray(value['places']) ||
    !(value['places'] as unknown[]).every((place) => isText(place) && PLACES.includes(place))
  ) {
    return null;
  }
  return {
    kind: 'post',
    id: value['id'],
    title: value['title'],
    inTrash: value['inTrash'],
    places: value['places'] as PhotoUsePlace[],
  };
}
