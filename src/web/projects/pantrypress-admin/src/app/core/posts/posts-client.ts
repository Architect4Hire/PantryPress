import { inject, Injectable } from '@angular/core';
import { ApiClient } from '../api/api-client';
import { apiPath } from '../api/api-path';
import { ApiResult, isRecord, UNEXPECTED_CODE, UNEXPECTED_TITLE } from '../api/api-problem';
import {
  BLOCK_DOCUMENT_VERSION,
  BLOCK_TYPES,
  type BlockDocument,
  type TopLevelBlock,
} from './block-document';

/**
 * Where a post stands with its readers (`PostStatus`), as the API spells it. Wire names, never renamed. `publishing` is a
 * post published and on its way: its page is being built, and it reads `published` once the build confirms (PP5.14).
 */
export type PostStatus = 'draft' | 'scheduled' | 'published' | 'unpublished' | 'publishing';

const STATUSES: readonly string[] = [
  'draft',
  'scheduled',
  'published',
  'unpublished',
  'publishing',
] satisfies PostStatus[];

/**
 * Where a post stands with the blog's reviewers (`PostReviewState`, POST-010, PP5.17): never a status, since a post waiting
 * for review may be a draft, one taken down, or an update to a live post. Wire names, never renamed.
 */
export type PostReviewState = 'none' | 'submitted' | 'returned';

const REVIEW_STATES: readonly string[] = [
  'none',
  'submitted',
  'returned',
] satisfies PostReviewState[];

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
  /** Sent back as read: a save without one clears it (PP6.1b). */
  readonly featuredImage: PostImage | null;
  /** Sent back as read, as `featuredImage` is. */
  readonly pinnableImage: PostImage | null;
  readonly categoryIds: readonly string[];
  readonly tagIds: readonly string[];
}

/**
 * A featured or pinnable image (`PostImage`, PP6.1b): a photo from the blog's library, by id, and this post's words for it
 * - for the featured image, what it shows, for readers who can't see it; for the pinnable image, what Pinterest shows
 * with it. Empty words are none.
 */
export interface PostImage {
  readonly mediaId: string;
  readonly alt: string;
}

/** What the last save kept in the post's history (`PostRevisionSaved`). */
export interface PostRevisionSaved {
  readonly id: string;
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
  /**
   * What its author is called now, whether or not they still write here (PP5.19); null for no byline, no name set, or a
   * closed account. Never sent back: a name is its account's to set.
   */
  readonly authorName: string | null;
  readonly seoTitle: string | null;
  readonly metaDescription: string | null;
  readonly canonicalUrl: string | null;
  readonly featuredImage: PostImage | null;
  readonly pinnableImage: PostImage | null;
  readonly status: PostStatus;
  readonly scheduledAt: string | null;
  readonly firstPublishedAt: string | null;
  /**
   * Its "Updated on" date: when a publish last changed what readers read on its page (POST-007). Null until the first
   * such change after its first publish.
   */
  readonly updatedOn: string | null;
  /** Set while the post is in the trash: it reads, and refuses a save (`post-deleted`). */
  readonly deletedAt: string | null;
  /** Where it stands with the blog's reviewers. */
  readonly review: PostReviewState;
  /** What a reviewer wrote when they sent it back, exactly as written; null otherwise. */
  readonly reviewNote: string | null;
  /** When it was submitted or sent back; null unless it is one of those. */
  readonly reviewChangedAt: string | null;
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
  readonly authorName: string | null;
  readonly status: PostStatus;
  readonly scheduledAt: string | null;
  readonly firstPublishedAt: string | null;
  readonly updatedOn: string | null;
  readonly deletedAt: string | null;
  readonly review: PostReviewState;
  readonly reviewChangedAt: string | null;
  readonly createdAt: string;
  readonly updatedAt: string;
}

/** A page of posts, most recently edited first; `nextCursor` is null on the last. */
export interface PostSummaryPage {
  readonly items: readonly PostSummary[];
  readonly nextCursor: string | null;
}

/**
 * Which address a put-back asks for (PP5.21): `{ slug }` for one the person chose, which the server never moves for
 * them, or `{ derive: true }` to have the server settle the first free one counting up from the post's own. Left out
 * altogether, the post goes back to its own address or hears that another post has it.
 */
export type PostPutBackAddress = { readonly slug: string } | { readonly derive: true };

/** Which posts to list (`ListPostsQuery`). A cursor continues only the list it came from. */
export interface PostListQuery {
  readonly limit?: number;
  readonly cursor?: string;
  readonly deleted?: boolean;
  readonly status?: PostStatus;
  readonly mine?: boolean;
  readonly search?: string;
  /** Only the posts at this point with their reviewers: `submitted` is a reviewer's queue (PP5.17). */
  readonly review?: PostReviewState;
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

/**
 * Someone a post may be by (`PostAuthor`, PP5.19): who they are to a byline, and nothing else about them. `name` is the
 * name on their account, null while they have not set one; there is never an address, a role, or a status here.
 */
export interface PostAuthor {
  readonly id: string;
  readonly name: string | null;
}

/** A page of the people a post may be by; `nextCursor` is null on the last. */
export interface PostAuthorPage {
  readonly items: readonly PostAuthor[];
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
/** Readers see the post, or soon will, so it is taken down or unscheduled before it is deleted (409). */
export const POST_NOT_DRAFT_CODE = 'post-not-draft';
/** That post has no version with that id - unknown, or another post's (404). */
export const POST_REVISION_NOT_FOUND_CODE = 'post-revision-not-found';

/** The readiness check found something that stops the post being published (409): read the readiness again. */
export const POST_NOT_READY_CODE = 'post-not-ready';
/** Readers are shown nothing to take down: the post is a draft or set for later (409). */
export const POST_NOT_PUBLISHED_CODE = 'post-not-published';
/** Readers see the post, or soon will, so it is not set for later; an update is published now (409). */
export const POST_ALREADY_LIVE_CODE = 'post-already-live';
/** The post is set to publish later: cancel its time first (409). */
export const POST_SCHEDULED_CODE = 'post-scheduled';
/** The post isn't waiting for review: someone already answered it (409). Read it again. */
export const POST_NOT_SUBMITTED_CODE = 'post-not-submitted';
/** The blog asks for an Author's posts to be reviewed: submit instead (403). */
export const REVIEW_REQUIRED_CODE = 'review-required';

/** Whether a readiness item stops the post being published (`PostReadinessSeverity`). Wire names. */
export type PostReadinessSeverity = 'blocking' | 'warning';

/**
 * What the readiness check finds (`PostReadinessCode`, PP5.13). Wire names, never renamed. New codes may be added: an item
 * with a code this app does not know reads `code: null`, and is shown by its message and its severity.
 */
export type PostReadinessCode =
  | 'email-not-verified'
  | 'slug-reserved'
  | 'placeholder-left'
  | 'meta-description-missing'
  | 'author-missing'
  | 'image-alt-missing'
  | 'recipe-group-empty'
  | 'recipe-search-gap'
  | 'recipe-archived'
  | 'photo-unavailable'
  | 'featured-image-missing';

const READINESS_CODES: readonly string[] = [
  'email-not-verified',
  'slug-reserved',
  'placeholder-left',
  'meta-description-missing',
  'author-missing',
  'image-alt-missing',
  'recipe-group-empty',
  'recipe-search-gap',
  'recipe-archived',
  'photo-unavailable',
  'featured-image-missing',
] satisfies PostReadinessCode[];

/** One thing the readiness check found (`PostReadinessItem`). */
export interface PostReadinessItem {
  /** Null for a code this app does not know yet: show its message, and go by its severity. */
  readonly code: PostReadinessCode | null;
  readonly severity: PostReadinessSeverity;
  /** Plain words for the person, as the server wrote them. */
  readonly message: string;
  /** Where in the post it is, relative to the post's content (`metaDescription`, `body.doc.content[3].attrs.alt`). */
  readonly path: string | null;
  readonly recipeId: string | null;
  readonly recipeIssue: string | null;
}

/** What stands between a post and publishing, as last saved at `version` (`PostReadiness`). */
export interface PostReadiness {
  readonly postId: string;
  readonly version: string;
  readonly ready: boolean;
  readonly items: readonly PostReadinessItem[];
}

/** What publishing did (`PostPublished`): the post as it now stands, and the published version readers will see. */
export interface PostPublished {
  readonly current: PostDetail;
  readonly changed: boolean;
  readonly revision: string;
  readonly number: number;
  readonly at: string;
}

/** What setting a post for later did (`PostScheduled`): `localDate` and `localTime` are in `timeZone`, the site's. */
export interface PostScheduled {
  readonly current: PostDetail;
  readonly changed: boolean;
  readonly scheduledAt: string;
  readonly timeZone: string;
  readonly localDate: string;
  readonly localTime: string;
}

/** What taking down, cancelling a time, submitting, or sending back did: the post as it now stands. */
export interface PostChanged {
  readonly current: PostDetail;
  readonly changed: boolean;
}

/** The versioned actions that answer with the post alone (PP5.14, PP5.16, PP5.17). */
export type PostAction = 'unpublish' | 'unschedule' | 'submit';

/** Whether a kept version was a save point or what readers were shown (`PostRevisionKind`). Wire names. */
export type PostRevisionKind = 'draft' | 'published';

const REVISION_KINDS: readonly string[] = ['draft', 'published'] satisfies PostRevisionKind[];

/** One version in a post's history (`PostRevisionSummary`). */
export interface PostRevisionSummary {
  readonly id: string;
  readonly number: number;
  readonly kind: PostRevisionKind;
  readonly at: string;
}

/** A page of a post's history, newest first; `nextCursor` is null on the last. */
export interface PostRevisionPage {
  readonly items: readonly PostRevisionSummary[];
  readonly nextCursor: string | null;
}

/** The fields a comparison reports, in its fixed order (`PostField`). Wire names, never renamed. */
export type PostComparedField =
  'title' | 'slug' | 'excerpt' | 'seo-title' | 'meta-description' | 'canonical-url';

const COMPARED_FIELDS: readonly string[] = [
  'title',
  'slug',
  'excerpt',
  'seo-title',
  'meta-description',
  'canonical-url',
] satisfies PostComparedField[];

/** One field on both sides of a comparison, exactly as written (`PostFieldComparison`). */
export interface PostFieldComparison {
  readonly field: PostComparedField;
  readonly from: string | null;
  readonly to: string | null;
  readonly changed: boolean;
}

/** What became of one block (`PostBlockChangeKind`). Wire names. */
export type PostBlockChangeKind = 'unchanged' | 'added' | 'removed';

const BLOCK_CHANGE_KINDS: readonly string[] = [
  'unchanged',
  'added',
  'removed',
] satisfies PostBlockChangeKind[];

/**
 * One block of the body in a comparison (`PostBlockChange`): the stored node itself, in the canonical form the server
 * keeps, and where it was and is. A block edited in place is a `removed` then an `added`.
 */
export interface PostBlockChange {
  readonly kind: PostBlockChangeKind;
  readonly block: TopLevelBlock;
  readonly fromIndex: number | null;
  readonly toIndex: number | null;
}

/** One side of a comparison: a kept version, or the post as it stands (`revision` and `number` null). */
export interface PostRevisionSide {
  readonly revision: string | null;
  readonly number: number | null;
  readonly at: string;
}

/** What changed between two versions of a post (`PostRevisionComparison`). */
export interface PostRevisionComparison {
  readonly from: PostRevisionSide;
  readonly to: PostRevisionSide;
  readonly fields: readonly PostFieldComparison[];
  readonly blocks: readonly PostBlockChange[];
}

/**
 * What putting a version back did (`PostRevisionRestored`): the post as it now stands - carry on from its `version` -
 * and `kept`, the version holding the words it replaced, which puts them back.
 */
export interface PostRevisionRestored {
  readonly current: PostDetail;
  readonly changed: boolean;
  readonly revision: string;
  readonly number: number;
  readonly at: string;
  readonly kept: string | null;
}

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
    for (const name of ['cursor', 'status', 'search', 'review'] as const) {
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

  /**
   * Puts the post in the trash and frees its web address (204). Its words, its history, and the words it is filed under
   * are all kept, and `restore` brings it back. Deleting a post already in the trash changes nothing. Only a post no
   * reader sees goes in it: one readers see, or are about to, is `post-not-draft` until it is taken down or unscheduled.
   */
  async delete(slug: string, id: string, idempotencyKey: string): Promise<ApiResult<void>> {
    return empty(
      await this.api.delete<unknown>(apiPath`sites/${slug}/posts/${id}`, { idempotencyKey }),
    );
  }

  /**
   * Puts a post back from the trash and answers with the post as it now stands (PP5.21). Its address was freed when it
   * went to the trash, so `address` says which one it comes back at: left out for its own, which is `post-slug-taken`
   * when another post took it; `{ slug }` for that address, which is never moved for you; or `{ derive: true }` to have
   * the first free address counting up from its own. An object either way, never a bare word, because every word a
   * caller could mean as a sign is also an address a post may hold.
   */
  async restore(
    slug: string,
    id: string,
    idempotencyKey: string,
    address?: PostPutBackAddress,
  ): Promise<ApiResult<PostDetail>> {
    const body =
      address === undefined
        ? undefined
        : 'derive' in address
          ? { deriveSlug: true }
          : { slug: address.slug };
    return read(
      await this.api.post<unknown>(apiPath`sites/${slug}/posts/${id}/restore`, {
        ...(body === undefined ? {} : { body }),
        idempotencyKey,
      }),
      readPostDetail,
    );
  }

  /** A page of the post's kept versions, newest first (PP5.12). */
  async history(slug: string, id: string, cursor?: string): Promise<ApiResult<PostRevisionPage>> {
    const query: Record<string, string> = {};
    if (cursor) {
      query['cursor'] = cursor;
    }
    return read(
      await this.api.get<unknown>(apiPath`sites/${slug}/posts/${id}/revisions`, { query }),
      readPostRevisionPage,
    );
  }

  /** What changed between two versions; a null side is the post as it stands now. */
  async compare(
    slug: string,
    id: string,
    from: string | null,
    to: string | null,
  ): Promise<ApiResult<PostRevisionComparison>> {
    const query: Record<string, string> = {};
    if (from !== null) {
      query['from'] = from;
    }
    if (to !== null) {
      query['to'] = to;
    }
    return read(
      await this.api.get<unknown>(apiPath`sites/${slug}/posts/${id}/revisions/compare`, { query }),
      readPostRevisionComparison,
    );
  }

  /**
   * Puts a version's words back into the post, if it is still `version`, and answers with the post as it now stands.
   * Not safe to repeat without its key: send the same key with a retry.
   */
  async restoreRevision(
    slug: string,
    id: string,
    revision: string,
    version: string,
    idempotencyKey: string,
  ): Promise<ApiResult<PostRevisionRestored>> {
    return read(
      await this.api.post<unknown>(
        apiPath`sites/${slug}/posts/${id}/revisions/${revision}/restore`,
        { body: { version }, idempotencyKey },
      ),
      readPostRevisionRestored,
    );
  }

  /**
   * What stands between the post and publishing, as last saved (PP5.13). Saves nothing; settle the editor's saves first,
   * so the answer is about what is on the screen.
   */
  async readiness(slug: string, id: string): Promise<ApiResult<PostReadiness>> {
    return read(
      await this.api.get<unknown>(apiPath`sites/${slug}/posts/${id}/readiness`),
      readPostReadiness,
    );
  }

  /**
   * Publishes the post as last saved at `version` (PP5.14): `publishing` until its page is built. A reviewer's approval of
   * a post waiting for review (`approve`, PP5.17) publishes it the same way and answers the same. Send the same key only
   * with a retry of a lost answer; a refusal is replayed for its key, so anything after one goes with a new key.
   */
  async publish(
    slug: string,
    id: string,
    version: string,
    idempotencyKey: string,
    action: 'publish' | 'approve' = 'publish',
  ): Promise<ApiResult<PostPublished>> {
    const path =
      action === 'approve'
        ? apiPath`sites/${slug}/posts/${id}/approve`
        : apiPath`sites/${slug}/posts/${id}/publish`;
    return read(
      await this.api.post<unknown>(path, { body: { version }, idempotencyKey }),
      readPostPublished,
    );
  }

  /** Takes the post down, cancels its time, or submits it for review, if it is still `version` (PP5.14, 5.16, 5.17). */
  async act(
    slug: string,
    id: string,
    action: PostAction,
    version: string,
    idempotencyKey: string,
  ): Promise<ApiResult<PostChanged>> {
    const path =
      action === 'unpublish'
        ? apiPath`sites/${slug}/posts/${id}/unpublish`
        : action === 'unschedule'
          ? apiPath`sites/${slug}/posts/${id}/unschedule`
          : apiPath`sites/${slug}/posts/${id}/submit`;
    return read(
      await this.api.post<unknown>(path, { body: { version }, idempotencyKey }),
      readPostChanged,
    );
  }

  /** Sets the post to publish at `date` (`yyyy-MM-dd`) and `time` (`HH:mm`), read in the site's own time zone (PP5.16). */
  async schedule(
    slug: string,
    id: string,
    version: string,
    date: string,
    time: string,
    idempotencyKey: string,
  ): Promise<ApiResult<PostScheduled>> {
    return read(
      await this.api.post<unknown>(apiPath`sites/${slug}/posts/${id}/schedule`, {
        body: { version, date, time },
        idempotencyKey,
      }),
      readPostScheduled,
    );
  }

  /** Sends a post waiting for review back to its author, with a note (PP5.17). Editors and Owners only. */
  async sendBack(
    slug: string,
    id: string,
    version: string,
    note: string,
    idempotencyKey: string,
  ): Promise<ApiResult<PostChanged>> {
    return read(
      await this.api.post<unknown>(apiPath`sites/${slug}/posts/${id}/return`, {
        body: { version, note },
        idempotencyKey,
      }),
      readPostChanged,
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

  /**
   * A page of the people this caller's posts may be by (PP5.19): an Owner or Editor the blog's active members, an
   * Author themself alone. Someone already a post's author who has been suspended or has left is in no page.
   */
  async postAuthors(slug: string, cursor?: string): Promise<ApiResult<PostAuthorPage>> {
    const query: Record<string, string | number> = { limit: 100 };
    if (cursor) {
      query['cursor'] = cursor;
    }
    return read(
      await this.api.get<unknown>(apiPath`sites/${slug}/post-authors`, { query }),
      readPostAuthorPage,
    );
  }

  /** Everyone the caller's posts may be by, page after page: the order the route gives says nothing, so sort to show. */
  async allPostAuthors(slug: string): Promise<ApiResult<readonly PostAuthor[]>> {
    const all: PostAuthor[] = [];
    let cursor: string | undefined;
    // A blog's members are few; the loop stops at the last page, or at a page that does not move on.
    for (let page = 0; page < 50; page++) {
      const result = await this.postAuthors(slug, cursor);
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
 * One person a post may be by: an id, and a name that is theirs or null. Anything else is not one. An empty id is not
 * one either: the editor spells nobody that way (PP5.20), so reading one would show a real person as "No one yet".
 */
const readPostAuthor: Reader<PostAuthor> = (body) => {
  if (!isRecord(body) || !isString(body['id']) || body['id'] === '') {
    return null;
  }
  const name = optional(body['name'], isString);
  return name === undefined ? null : { id: body['id'], name };
};

export const readPostAuthorPage: Reader<PostAuthorPage> = (body) => {
  if (!isRecord(body)) {
    return null;
  }
  const items = listOf(body['items'], readPostAuthor);
  const nextCursor = optional(body['nextCursor'], isString);
  return items === null || nextCursor === undefined ? null : { items, nextCursor };
};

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
  isString(body['id']) &&
  typeof body['number'] === 'number' &&
  Number.isInteger(body['number']) &&
  isTimestamp(body['at']) &&
  typeof body['outcome'] === 'string' &&
  OUTCOMES.includes(body['outcome'])
    ? {
        id: body['id'],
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
  const authorName = optional(body['authorName'], isString);
  const scheduledAt = optional(body['scheduledAt'], isTimestamp);
  const firstPublishedAt = optional(body['firstPublishedAt'], isTimestamp);
  const updatedOn = optional(body['updatedOn'], isTimestamp);
  const deletedAt = optional(body['deletedAt'], isTimestamp);
  const reviewChangedAt = optional(body['reviewChangedAt'], isTimestamp);
  if (
    typeof body['review'] !== 'string' ||
    !REVIEW_STATES.includes(body['review']) ||
    reviewChangedAt === undefined ||
    excerpt === undefined ||
    authorId === undefined ||
    authorName === undefined ||
    scheduledAt === undefined ||
    firstPublishedAt === undefined ||
    updatedOn === undefined ||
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
    authorName,
    status: body['status'],
    scheduledAt,
    firstPublishedAt,
    updatedOn,
    deletedAt,
    review: body['review'] as PostReviewState,
    reviewChangedAt,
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
  const featuredImage = readImage(body['featuredImage']);
  const pinnableImage = readImage(body['pinnableImage']);
  const reviewNote = optional(body['reviewNote'], isString);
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
    featuredImage === undefined ||
    pinnableImage === undefined ||
    reviewNote === undefined ||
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
    featuredImage,
    pinnableImage,
    reviewNote,
    categories,
    tags,
    revision,
  };
};

/** An image as a post answers with it: null for none, and undefined - a malformed answer - for anything else. */
function readImage(value: unknown): PostImage | null | undefined {
  if (value === null) {
    return null;
  }
  return isRecord(value) && isString(value['mediaId']) && isString(value['alt'])
    ? { mediaId: value['mediaId'], alt: value['alt'] }
    : undefined;
}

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

const isWholeNumber = (value: unknown): value is number =>
  typeof value === 'number' && Number.isInteger(value);

/** Block types a top-level block can be: everything but the document, a run of text, and a list item. */
const TOP_LEVEL_TYPES: readonly string[] = BLOCK_TYPES.filter(
  (type) => type !== 'doc' && type !== 'text' && type !== 'listItem',
);

/**
 * A compared block: one top-level node as the server stores it. Only its type is read here; the preview reads the rest
 * defensively, since the tree is the server's canonical form of what it accepted (PP5.2).
 */
const readTopLevelBlock: Reader<TopLevelBlock> = (body) =>
  isRecord(body) && typeof body['type'] === 'string' && TOP_LEVEL_TYPES.includes(body['type'])
    ? (body as unknown as TopLevelBlock)
    : null;

const readRevisionSummary: Reader<PostRevisionSummary> = (body) =>
  isRecord(body) &&
  isString(body['id']) &&
  isWholeNumber(body['number']) &&
  typeof body['kind'] === 'string' &&
  REVISION_KINDS.includes(body['kind']) &&
  isTimestamp(body['at'])
    ? {
        id: body['id'],
        number: body['number'],
        kind: body['kind'] as PostRevisionKind,
        at: body['at'],
      }
    : null;

export const readPostRevisionPage: Reader<PostRevisionPage> = (body) => {
  if (!isRecord(body)) {
    return null;
  }
  const items = listOf(body['items'], readRevisionSummary);
  const nextCursor = optional(body['nextCursor'], isString);
  return items === null || nextCursor === undefined ? null : { items, nextCursor };
};

const readSide: Reader<PostRevisionSide> = (body) => {
  if (!isRecord(body) || !isTimestamp(body['at'])) {
    return null;
  }
  const revision = optional(body['revision'], isString);
  const number = optional(body['number'], isWholeNumber);
  // A side is a kept version (both set) or the post as it stands (both null), never half of each.
  return revision === undefined || number === undefined || (revision === null) !== (number === null)
    ? null
    : { revision, number, at: body['at'] };
};

const readFieldComparison: Reader<PostFieldComparison> = (body) => {
  if (
    !isRecord(body) ||
    typeof body['field'] !== 'string' ||
    !COMPARED_FIELDS.includes(body['field']) ||
    typeof body['changed'] !== 'boolean'
  ) {
    return null;
  }
  const from = optional(body['from'], isString);
  const to = optional(body['to'], isString);
  return from === undefined || to === undefined
    ? null
    : { field: body['field'] as PostComparedField, from, to, changed: body['changed'] };
};

const readBlockChange: Reader<PostBlockChange> = (body) => {
  if (
    !isRecord(body) ||
    typeof body['kind'] !== 'string' ||
    !BLOCK_CHANGE_KINDS.includes(body['kind'])
  ) {
    return null;
  }
  const block = readTopLevelBlock(body['block']);
  const fromIndex = optional(body['fromIndex'], isWholeNumber);
  const toIndex = optional(body['toIndex'], isWholeNumber);
  return block === null || fromIndex === undefined || toIndex === undefined
    ? null
    : { kind: body['kind'] as PostBlockChangeKind, block, fromIndex, toIndex };
};

export const readPostRevisionComparison: Reader<PostRevisionComparison> = (body) => {
  if (!isRecord(body)) {
    return null;
  }
  const from = readSide(body['from']);
  const to = readSide(body['to']);
  const fields = listOf(body['fields'], readFieldComparison);
  const blocks = listOf(body['blocks'], readBlockChange);
  return from === null || to === null || fields === null || blocks === null
    ? null
    : { from, to, fields, blocks };
};

export const readPostRevisionRestored: Reader<PostRevisionRestored> = (body) => {
  if (
    !isRecord(body) ||
    typeof body['changed'] !== 'boolean' ||
    !isString(body['revision']) ||
    !isWholeNumber(body['number']) ||
    !isTimestamp(body['at'])
  ) {
    return null;
  }
  const current = readPostDetail(body['current']);
  const kept = optional(body['kept'], isString);
  return current === null || kept === undefined
    ? null
    : {
        current,
        changed: body['changed'],
        revision: body['revision'],
        number: body['number'],
        at: body['at'],
        kept,
      };
};

const readReadinessItem: Reader<PostReadinessItem> = (body) => {
  if (
    !isRecord(body) ||
    (body['severity'] !== 'blocking' && body['severity'] !== 'warning') ||
    !isString(body['message']) ||
    !isString(body['code'])
  ) {
    return null;
  }
  const path = optional(body['path'], isString);
  const recipeId = optional(body['recipeId'], isString);
  const recipeIssue = optional(body['recipeIssue'], isString);
  if (path === undefined || recipeId === undefined || recipeIssue === undefined) {
    return null;
  }
  return {
    // A code this app does not know yet is kept by its message and severity, never dropped (PP5.13's hand-off).
    code: READINESS_CODES.includes(body['code']) ? (body['code'] as PostReadinessCode) : null,
    severity: body['severity'],
    message: body['message'],
    path,
    recipeId,
    recipeIssue,
  };
};

export const readPostReadiness: Reader<PostReadiness> = (body) => {
  if (
    !isRecord(body) ||
    !isString(body['postId']) ||
    !isString(body['version']) ||
    typeof body['ready'] !== 'boolean'
  ) {
    return null;
  }
  const items = listOf(body['items'], readReadinessItem);
  return items === null
    ? null
    : { postId: body['postId'], version: body['version'], ready: body['ready'], items };
};

export const readPostPublished: Reader<PostPublished> = (body) => {
  if (
    !isRecord(body) ||
    typeof body['changed'] !== 'boolean' ||
    !isString(body['revision']) ||
    !isWholeNumber(body['number']) ||
    !isTimestamp(body['at'])
  ) {
    return null;
  }
  const current = readPostDetail(body['current']);
  return current === null
    ? null
    : {
        current,
        changed: body['changed'],
        revision: body['revision'],
        number: body['number'],
        at: body['at'],
      };
};

export const readPostChanged: Reader<PostChanged> = (body) => {
  if (!isRecord(body) || typeof body['changed'] !== 'boolean') {
    return null;
  }
  const current = readPostDetail(body['current']);
  return current === null ? null : { current, changed: body['changed'] };
};

const isLocalDate = (value: unknown): value is string =>
  typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value);
const isLocalTime = (value: unknown): value is string =>
  typeof value === 'string' && /^\d{2}:\d{2}$/.test(value);

export const readPostScheduled: Reader<PostScheduled> = (body) => {
  if (
    !isRecord(body) ||
    typeof body['changed'] !== 'boolean' ||
    !isTimestamp(body['scheduledAt']) ||
    !isString(body['timeZone']) ||
    !isLocalDate(body['localDate']) ||
    !isLocalTime(body['localTime'])
  ) {
    return null;
  }
  const current = readPostDetail(body['current']);
  return current === null
    ? null
    : {
        current,
        changed: body['changed'],
        scheduledAt: body['scheduledAt'],
        timeZone: body['timeZone'],
        localDate: body['localDate'],
        localTime: body['localTime'],
      };
};
