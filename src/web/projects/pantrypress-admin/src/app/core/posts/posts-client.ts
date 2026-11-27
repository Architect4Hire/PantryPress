import { inject, Injectable } from '@angular/core';
import { ApiClient } from '../api/api-client';
import { apiPath } from '../api/api-path';
import { ApiResult, isRecord, UNEXPECTED_CODE, UNEXPECTED_TITLE } from '../api/api-problem';
import { BLOCK_DOCUMENT_VERSION, type BlockDocument } from './block-document';

/** Where a post stands with its readers (`PostStatus`), as the API spells it. Wire names, never renamed. */
export type PostStatus = 'draft' | 'scheduled' | 'published' | 'unpublished';

const STATUSES: readonly string[] = [
  'draft',
  'scheduled',
  'published',
  'unpublished',
] satisfies PostStatus[];

/** What a save did to the post's history (`PostRevisionSaveOutcome`): kept a version, joined the last, or nothing new. */
export type PostRevisionOutcome = 'created' | 'coalesced' | 'unchanged';

const OUTCOMES: readonly string[] = [
  'created',
  'coalesced',
  'unchanged',
] satisfies PostRevisionOutcome[];

/** A category or tag a post is filed under. */
export interface PostTermRef {
  readonly id: string;
  readonly name: string;
  readonly slug: string;
}

/**
 * A whole post as the editor saves it (`PostContent`, PP5.6): every field, as the person sees it. A save sends the post
 * back as it was read - `authorId` included, since a save without one clears the byline - and leaves nothing out.
 * `slug` is null on a new post to have the address made from the title.
 */
export interface PostContent {
  readonly title: string;
  readonly slug: string | null;
  readonly excerpt: string | null;
  readonly body: BlockDocument;
  readonly authorId: string | null;
  readonly seoTitle: string | null;
  readonly metaDescription: string | null;
  readonly canonicalUrl: string | null;
  readonly categoryIds: readonly string[];
  readonly tagIds: readonly string[];
}

/** What the last save kept in the post's history (`PostRevisionSaved`). */
export interface PostRevisionSaved {
  readonly number: number;
  readonly at: string;
  readonly outcome: PostRevisionOutcome;
}

/** A post's working copy, whole (`PostDetail`). Send `version` back unchanged with the next save. */
export interface PostDetail {
  readonly id: string;
  readonly version: string;
  readonly title: string;
  readonly slug: string;
  readonly excerpt: string | null;
  readonly body: BlockDocument;
  readonly authorId: string | null;
  readonly seoTitle: string | null;
  readonly metaDescription: string | null;
  readonly canonicalUrl: string | null;
  readonly status: PostStatus;
  readonly scheduledAt: string | null;
  readonly firstPublishedAt: string | null;
  /** Set while the post is in the trash: it reads, and refuses a save (`post-deleted`). */
  readonly deletedAt: string | null;
  readonly categories: readonly PostTermRef[];
  readonly tags: readonly PostTermRef[];
  readonly createdAt: string;
  readonly updatedAt: string;
  /** What this answer's save kept; absent on a read. */
  readonly revision: PostRevisionSaved | null;
}

/** One post in a list (`PostSummary`). */
export interface PostSummary {
  readonly id: string;
  readonly version: string;
  readonly title: string;
  readonly slug: string;
  readonly excerpt: string | null;
  readonly authorId: string | null;
  readonly status: PostStatus;
  readonly scheduledAt: string | null;
  readonly firstPublishedAt: string | null;
  readonly deletedAt: string | null;
  readonly createdAt: string;
  readonly updatedAt: string;
}

/** A page of posts, most recently edited first; `nextCursor` is null on the last. */
export interface PostSummaryPage {
  readonly items: readonly PostSummary[];
  readonly nextCursor: string | null;
}

/** Which posts to list (`ListPostsQuery`). A cursor continues only the list it came from. */
export interface PostListQuery {
  readonly limit?: number;
  readonly cursor?: string;
  readonly deleted?: boolean;
  readonly status?: PostStatus;
  readonly mine?: boolean;
  readonly search?: string;
}

/** Whether a word files a post under a shelf or a looser tag (`PostTermKind`). */
export type PostTermKind = 'category' | 'tag';

/** A category or tag of the site (`PostTermDetail`). */
export interface PostTerm {
  readonly id: string;
  readonly version: string;
  readonly kind: PostTermKind;
  readonly name: string;
  readonly slug: string;
  readonly description: string | null;
}

export interface PostTermPage {
  readonly items: readonly PostTerm[];
  readonly nextCursor: string | null;
}

/** No post on this site has that id - unknown, another site's, or for an Author someone else's (404): one answer. */
export const POST_NOT_FOUND_CODE = 'post-not-found';
/** The post changed since this version was read (409). Read it again; save with a new `Idempotency-Key`. */
export const POST_CHANGED_CODE = 'post-changed';
/** The post is in the trash; put it back before saving (409). */
export const POST_DELETED_CODE = 'post-deleted';
/** Another post of the blog is at that address (409). */
export const POST_SLUG_TAKEN_CODE = 'post-slug-taken';

/**
 * A site's posts and the words they are filed under (PP5.5, PP5.6) on ApiService's admin surface, through the gateway.
 * Every call names the site by the route's slug alone; the site policy and the Posts facade decide who reaches what. No
 * call sends a site id. Every write takes the caller's `Idempotency-Key`: one per thing the person did, sent again with
 * its retry, and renewed after a refusal the person can fix.
 */
@Injectable({ providedIn: 'root' })
export class PostsClient {
  private readonly api = inject(ApiClient);

  /** A page of the site's posts; only the options given are sent. */
  async list(slug: string, options: PostListQuery = {}): Promise<ApiResult<PostSummaryPage>> {
    const query: Record<string, string | number | boolean> = {};
    if (Number.isInteger(options.limit)) {
      query['limit'] = options.limit as number;
    }
    for (const name of ['deleted', 'mine'] as const) {
      if (options[name] !== undefined) {
        query[name] = options[name] as boolean;
      }
    }
    for (const name of ['cursor', 'status', 'search'] as const) {
      const value = options[name];
      if (typeof value === 'string' && value !== '') {
        query[name] = value;
      }
    }
    return read(
      await this.api.get<unknown>(apiPath`sites/${slug}/posts`, { query }),
      readPostSummaryPage,
    );
  }

  async get(slug: string, id: string): Promise<ApiResult<PostDetail>> {
    return read(await this.api.get<unknown>(apiPath`sites/${slug}/posts/${id}`), readPostDetail);
  }

  /** Makes a draft no reader has seen, by the caller unless a byline is sent (201). */
  async create(
    slug: string,
    content: PostContent,
    idempotencyKey: string,
  ): Promise<ApiResult<PostDetail>> {
    return read(
      await this.api.post<unknown>(apiPath`sites/${slug}/posts`, { body: content, idempotencyKey }),
      readPostDetail,
    );
  }

  /** Replaces the working copy, if it is still `version`. Send the answer's `version` with the next save. */
  async update(
    slug: string,
    id: string,
    version: string,
    content: PostContent,
    idempotencyKey: string,
  ): Promise<ApiResult<PostDetail>> {
    return read(
      await this.api.put<unknown>(apiPath`sites/${slug}/posts/${id}`, {
        body: { version, content },
        idempotencyKey,
      }),
      readPostDetail,
    );
  }

  /** Puts a post back from the trash (204), if its address is still free. */
  async restore(slug: string, id: string, idempotencyKey: string): Promise<ApiResult<void>> {
    return empty(
      await this.api.post<unknown>(apiPath`sites/${slug}/posts/${id}/restore`, { idempotencyKey }),
    );
  }

  /** A page of the site's categories or tags, by name. */
  async terms(slug: string, kind: PostTermKind, cursor?: string): Promise<ApiResult<PostTermPage>> {
    const query: Record<string, string | number> = { limit: 100 };
    if (cursor) {
      query['cursor'] = cursor;
    }
    const path =
      kind === 'category' ? apiPath`sites/${slug}/categories` : apiPath`sites/${slug}/tags`;
    return read(await this.api.get<unknown>(path, { query }), readPostTermPage);
  }

  /** Every category or tag of the site, page after page. */
  async allTerms(slug: string, kind: PostTermKind): Promise<ApiResult<readonly PostTerm[]>> {
    const all: PostTerm[] = [];
    let cursor: string | undefined;
    // A site's words are few; the loop stops at the last page, or at a page that does not move on.
    for (let page = 0; page < 50; page++) {
      const result = await this.terms(slug, kind, cursor);
      if (!result.ok) {
        return result;
      }
      all.push(...result.value.items);
      if (result.value.nextCursor === null || result.value.nextCursor === cursor) {
        break;
      }
      cursor = result.value.nextCursor;
    }
    return { ok: true, status: 200, value: all };
  }

  /** Adds a category or tag (201), its address made from its name. Editors and Owners only. */
  async createTerm(
    slug: string,
    kind: PostTermKind,
    name: string,
    idempotencyKey: string,
  ): Promise<ApiResult<PostTerm>> {
    const path =
      kind === 'category' ? apiPath`sites/${slug}/categories` : apiPath`sites/${slug}/tags`;
    return read(
      await this.api.post<unknown>(path, {
        body: { name, slug: null, description: null },
        idempotencyKey,
      }),
      readPostTerm,
    );
  }
}

const UNREADABLE = <T>(status: number): ApiResult<T> => ({
  ok: false,
  problem: { status, code: UNEXPECTED_CODE, title: UNEXPECTED_TITLE },
});

function read<T>(result: ApiResult<unknown>, reader: Reader<T>): ApiResult<T> {
  if (!result.ok) {
    return result;
  }
  const value = reader(result.value);
  return value === null ? UNREADABLE(result.status) : { ok: true, status: result.status, value };
}

function empty(result: ApiResult<unknown>): ApiResult<void> {
  return result.ok ? { ok: true, status: result.status, value: undefined } : result;
}

// ---- Readers: each answer is checked field by field, and anything else is not one. ----

type Reader<T> = (value: unknown) => T | null;

const isString = (value: unknown): value is string => typeof value === 'string';
const isTimestamp = (value: unknown): value is string =>
  typeof value === 'string' &&
  /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/.test(value) &&
  !Number.isNaN(Date.parse(value));
const isStatus = (value: unknown): value is PostStatus =>
  typeof value === 'string' && STATUSES.includes(value);

/** A value that may be absent or null: null then, undefined when it is there and wrong. */
function optional<T>(value: unknown, test: (v: unknown) => v is T): T | null | undefined {
  if (value === null || value === undefined) {
    return null;
  }
  return test(value) ? value : undefined;
}

function listOf<T>(value: unknown, reader: Reader<T>): T[] | null {
  if (!Array.isArray(value)) {
    return null;
  }
  const items: T[] = [];
  for (const item of value as unknown[]) {
    const read = reader(item);
    if (read === null) {
      return null;
    }
    items.push(read);
  }
  return items;
}

const readTermRef: Reader<PostTermRef> = (body) =>
  isRecord(body) && isString(body['id']) && isString(body['name']) && isString(body['slug'])
    ? { id: body['id'], name: body['name'], slug: body['slug'] }
    : null;

/**
 * The stored body: the envelope this app writes. Its tree is the server's canonical form of what it accepted (PP5.2),
 * and the editor checks it again on load, so here only the envelope is read.
 */
const readBody: Reader<BlockDocument> = (body) =>
  isRecord(body) &&
  body['version'] === BLOCK_DOCUMENT_VERSION &&
  isRecord(body['doc']) &&
  body['doc']['type'] === 'doc'
    ? (body as unknown as BlockDocument)
    : null;

const readRevision: Reader<PostRevisionSaved> = (body) =>
  isRecord(body) &&
  typeof body['number'] === 'number' &&
  Number.isInteger(body['number']) &&
  isTimestamp(body['at']) &&
  typeof body['outcome'] === 'string' &&
  OUTCOMES.includes(body['outcome'])
    ? {
        number: body['number'],
        at: body['at'],
        outcome: body['outcome'] as PostRevisionOutcome,
      }
    : null;

/** The fields a detail and a summary share, checked; null when any is wrong. */
function readCommon(body: Readonly<Record<string, unknown>>) {
  if (
    !isString(body['id']) ||
    !isString(body['version']) ||
    !isString(body['title']) ||
    !isString(body['slug']) ||
    !isStatus(body['status']) ||
    !isTimestamp(body['createdAt']) ||
    !isTimestamp(body['updatedAt'])
  ) {
    return null;
  }
  const excerpt = optional(body['excerpt'], isString);
  const authorId = optional(body['authorId'], isString);
  const scheduledAt = optional(body['scheduledAt'], isTimestamp);
  const firstPublishedAt = optional(body['firstPublishedAt'], isTimestamp);
  const deletedAt = optional(body['deletedAt'], isTimestamp);
  if (
    excerpt === undefined ||
    authorId === undefined ||
    scheduledAt === undefined ||
    firstPublishedAt === undefined ||
    deletedAt === undefined
  ) {
    return null;
  }
  return {
    id: body['id'],
    version: body['version'],
    title: body['title'],
    slug: body['slug'],
    excerpt,
    authorId,
    status: body['status'],
    scheduledAt,
    firstPublishedAt,
    deletedAt,
    createdAt: body['createdAt'],
    updatedAt: body['updatedAt'],
  };
}

export const readPostSummary: Reader<PostSummary> = (body) =>
  isRecord(body) ? readCommon(body) : null;

export const readPostSummaryPage: Reader<PostSummaryPage> = (body) => {
  if (!isRecord(body)) {
    return null;
  }
  const items = listOf(body['items'], readPostSummary);
  const nextCursor = optional(body['nextCursor'], isString);
  return items === null || nextCursor === undefined ? null : { items, nextCursor };
};

export const readPostDetail: Reader<PostDetail> = (body) => {
  if (!isRecord(body)) {
    return null;
  }
  const common = readCommon(body);
  const content = readBody(body['body']);
  const seoTitle = optional(body['seoTitle'], isString);
  const metaDescription = optional(body['metaDescription'], isString);
  const canonicalUrl = optional(body['canonicalUrl'], isString);
  const categories = listOf(body['categories'], readTermRef);
  const tags = listOf(body['tags'], readTermRef);
  const revision =
    body['revision'] === null || body['revision'] === undefined
      ? null
      : (readRevision(body['revision']) ?? undefined);
  if (
    common === null ||
    content === null ||
    seoTitle === undefined ||
    metaDescription === undefined ||
    canonicalUrl === undefined ||
    categories === null ||
    tags === null ||
    revision === undefined
  ) {
    return null;
  }
  return {
    ...common,
    body: content,
    seoTitle,
    metaDescription,
    canonicalUrl,
    categories,
    tags,
    revision,
  };
};

export const readPostTerm: Reader<PostTerm> = (body) => {
  if (
    !isRecord(body) ||
    !isString(body['id']) ||
    !isString(body['version']) ||
    (body['kind'] !== 'category' && body['kind'] !== 'tag') ||
    !isString(body['name']) ||
    !isString(body['slug'])
  ) {
    return null;
  }
  const description = optional(body['description'], isString);
  return description === undefined
    ? null
    : {
        id: body['id'],
        version: body['version'],
        kind: body['kind'],
        name: body['name'],
        slug: body['slug'],
        description,
      };
};

export const readPostTermPage: Reader<PostTermPage> = (body) => {
  if (!isRecord(body)) {
    return null;
  }
  const items = listOf(body['items'], readPostTerm);
  const nextCursor = optional(body['nextCursor'], isString);
  return items === null || nextCursor === undefined ? null : { items, nextCursor };
};
