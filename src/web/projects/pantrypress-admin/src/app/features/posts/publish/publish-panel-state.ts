import type { ApiProblem } from '../../../core/api/api-problem';
import {
  POST_ALREADY_LIVE_CODE,
  POST_NOT_PUBLISHED_CODE,
  POST_NOT_READY_CODE,
  POST_NOT_SUBMITTED_CODE,
  POST_SCHEDULED_CODE,
  type PostDetail,
  type PostReadinessCode,
  type PostReadinessItem,
  type PostStatus,
  REVIEW_REQUIRED_CODE,
} from '../../../core/posts/posts-client';
import type { SiteRole } from '../../../core/sites/sites-client';
import { WHO_CHOOSES } from '../byline';
import type { PpTone } from '@pantrypress/ui';
import type { PostField } from '../post-form';

/**
 * The publish panel's decisions (PP5.18), kept out of the component so each is tested on its own: what the panel offers
 * the caller, whether a schedule was missed, where a readiness item is in the post, and how times read. None of it is a
 * rule the server does not also hold: the server decides, and these only choose what to offer and how to say it.
 */

/** How long past its time a post still `scheduled` is taken as missed, not merely on its way (PP5.16's hand-off). */
export const MISSED_AFTER_MS = 2 * 60 * 1000;

/** The longest note a reviewer sends back (`PostReviewLimits`, PP5.17). */
export const MAX_REVIEW_NOTE = 1000;

/**
 * What the panel offers:
 * - `publish`: publish now, schedule, take down - anyone the blog does not ask to be reviewed;
 * - `submit`: an Author on a blog that asks for review, who submits instead (POST-010);
 * - `approve`: an Editor or Owner looking at a post waiting for review, who approves it or sends it back.
 */
export type PanelMode = 'publish' | 'submit' | 'approve';

export function panelMode(post: PostDetail, role: SiteRole, reviewRequired: boolean): PanelMode {
  if (role === 'author') {
    return reviewRequired ? 'submit' : 'publish';
  }
  return post.review === 'submitted' ? 'approve' : 'publish';
}

/** Readers see the post, or soon will: it is not set for later, and a change to it is published now. */
export function isLive(status: PostStatus): boolean {
  return status === 'published' || status === 'publishing';
}

/** A post still `scheduled` well after its time: the Worker found something stopping it, and published nothing. */
export function isMissed(post: Pick<PostDetail, 'status' | 'scheduledAt'>, now: number): boolean {
  if (post.status !== 'scheduled' || post.scheduledAt === null) {
    return false;
  }
  return Date.parse(post.scheduledAt) + MISSED_AFTER_MS < now;
}

/** A post's status in words and tone, the same on the list and in the editor. */
export function statusPill(
  status: PostStatus,
  missed: boolean,
): { readonly words: string; readonly tone: PpTone | 'neutral' } {
  if (missed) {
    return { words: 'Missed its time', tone: 'warning' };
  }
  switch (status) {
    case 'draft':
      return { words: 'Draft', tone: 'neutral' };
    case 'scheduled':
      return { words: 'Scheduled', tone: 'info' };
    case 'publishing':
      return { words: 'Publishing…', tone: 'info' };
    case 'published':
      return { words: 'Published', tone: 'success' };
    case 'unpublished':
      return { words: 'Taken down', tone: 'neutral' };
  }
}

/**
 * Why a missed schedule may have been missed, in plain words. The Worker's reason is in its log, not on the post, so
 * this says what is known and what is only likely, apart: something on the readiness list stops the post now; the blog
 * asks an Author for review (`MissedReviewRequired`); or else whoever set the time could not publish it then - their
 * role, the post's writer (`MissedNotTheirs`), their membership, their unconfirmed address - or it went wrong on our
 * side. Null until the check has answered: no reason is better than a wrong one.
 */
export function missedWords(
  items: readonly PostReadinessItem[] | null,
  role: SiteRole,
  reviewRequired: boolean,
): string | null {
  if (items === null) {
    return null;
  }
  if (items.some((item) => item.severity === 'blocking')) {
    return 'Something listed below stops it now. Put that right, then choose what to do.';
  }
  if (role === 'author' && reviewRequired) {
    return "This blog asks for its authors' posts to be reviewed, which may be why. Cancel the time, then submit it for review.";
  }
  return (
    'Nothing stops it now. This can happen when whoever set the time was no longer able to publish it, or when ' +
    'something went wrong on our side. You can publish it now or choose a new time.'
  );
}

/** Where a readiness item is: a box on the screen, a block of the body, or nowhere in the post (the caller's address). */
export type ItemTarget =
  | { readonly kind: 'field'; readonly field: PostField }
  | { readonly kind: 'block'; readonly index: number };

/**
 * The boxes a person can be taken to: every field with a box of its own on the editor screen. `authorId` is one for an
 * Owner or Editor, who choose the byline (PP5.20); an Author is offered no box, which is why a target is taken away
 * from an item they cannot act on (`whoFixes`).
 */
const BOXES: readonly PostField[] = [
  'title',
  'slug',
  'excerpt',
  'authorId',
  'seoTitle',
  'metaDescription',
  'canonicalUrl',
  // The post's own images (PP6.9): `featuredImage` (featured-image-missing), and `featuredImage.alt`, `…mediaId`, and the
  // same of `pinnableImage` (photo-unavailable, placeholder-left) - each the image's box, or its choose button.
  'featuredImage',
  'pinnableImage',
];

/**
 * Who can put a readiness item right, when the caller cannot: a sentence naming them, or null when it is the caller's
 * own to do (PP5.20). Only the byline is somebody else's: an Author's posts are theirs to write, and who a post is by
 * is an Editor's or the Owner's to choose, so the item is still listed - never hidden - and says so, with no way on.
 */
export function whoFixes(code: PostReadinessCode | null, role: SiteRole): string | null {
  return code === 'author-missing' && role === 'author' ? WHO_CHOOSES : null;
}

/**
 * The place a readiness item's path names (PP5.13): paths are relative to the post's content, as a save's field errors
 * are without their `content.` (`metaDescription`, `body.doc.content[3].attrs.alt`). A body path names its top-level
 * block, whatever it points at inside; a field with no box here, or no path at all, is null.
 */
export function targetOf(path: string | null): ItemTarget | null {
  if (path === null) {
    return null;
  }
  const relative = path.replace(/^content\./, '');
  const block = /^body\.doc\.content\[(\d+)\]/.exec(relative);
  if (block !== null) {
    return { kind: 'block', index: Number(block[1]) };
  }
  if (relative === 'body' || relative.startsWith('body.')) {
    return { kind: 'block', index: 0 };
  }
  const field = relative.split(/[.[]/, 1)[0];
  return (BOXES as readonly string[]).includes(field)
    ? { kind: 'field', field: field as PostField }
    : null;
}

const BOX_WORDS: Readonly<Partial<Record<PostField, string>>> = {
  title: 'Title',
  slug: 'Address',
  excerpt: 'Excerpt',
  authorId: "Who it's by",
  seoTitle: 'Search title',
  metaDescription: 'Search description',
  canonicalUrl: 'Original address',
  featuredImage: 'Featured image',
  pinnableImage: 'Pinterest image',
};

/** A place in words, so two items that read the same are told apart. */
export function placeWords(target: ItemTarget): string {
  return target.kind === 'field'
    ? (BOX_WORDS[target.field] ?? 'The post')
    : `Part ${target.index + 1} of the post`;
}

/** The time zone in words: `America/Chicago` is "Chicago time"; `UTC` stays itself. */
export function zoneWords(timeZone: string): string {
  if (timeZone === 'UTC' || timeZone === 'Etc/UTC') {
    return 'UTC';
  }
  const place = timeZone.split('/').pop() ?? timeZone;
  return `${place.replace(/_/g, ' ')} time`;
}

function parts(at: number, timeZone: string): Readonly<Record<string, string>> {
  const formatted = new Intl.DateTimeFormat('en-US', {
    timeZone,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(new Date(at));
  return Object.fromEntries(formatted.map((part) => [part.type, part.value]));
}

/** Today's date in the site's zone, `yyyy-MM-dd`: what a date box offers first. */
export function todayIn(timeZone: string, now: number): string {
  const p = parts(now, timeZone);
  return `${p['year']}-${p['month']}-${p['day']}`;
}

/** The wall-clock date and time an instant is in the site's zone: a scheduled post's time, as its boxes show it. */
export function wallClock(at: string, timeZone: string): { date: string; time: string } {
  const p = parts(Date.parse(at), timeZone);
  return { date: `${p['year']}-${p['month']}-${p['day']}`, time: `${p['hour']}:${p['minute']}` };
}

/** A `yyyy-MM-dd` date `days` later. */
export function addDays(date: string, days: number): string {
  const [year, month, day] = date.split('-').map(Number);
  return new Date(Date.UTC(year, month - 1, day + days)).toISOString().slice(0, 10);
}

/** An instant as the blog's readers would read it, in the site's zone: "Sunday, March 8, 2027 at 3:30 AM". */
export function instantWords(at: string, timeZone: string, locale: string): string {
  try {
    return new Intl.DateTimeFormat(locale || undefined, {
      dateStyle: 'full',
      timeStyle: 'short',
      timeZone,
    }).format(new Date(at));
  } catch {
    return new Intl.DateTimeFormat(undefined, { dateStyle: 'full', timeStyle: 'short' }).format(
      new Date(at),
    );
  }
}

/** A local time (`HH:mm`) in the site's words: "3:30 AM". */
export function timeWords(time: string, locale: string): string {
  const [hour, minute] = time.split(':').map(Number);
  const at = new Date(Date.UTC(2000, 0, 1, hour, minute));
  try {
    return new Intl.DateTimeFormat(locale || undefined, {
      timeStyle: 'short',
      timeZone: 'UTC',
    }).format(at);
  } catch {
    return time;
  }
}

/**
 * Whether a refusal may be the request's own answer lost on the way: the same request, under the same key, may be sent
 * again. Any other answer is final for its key, so whatever is sent next goes with a new one (PP5.14's hand-off).
 */
export function mayRetry(problem: ApiProblem): boolean {
  return (
    problem.status === 0 ||
    problem.status >= 500 ||
    problem.status === 408 ||
    problem.status === 429 ||
    (problem.status === 409 && problem.code === 'idempotency-key-in-use')
  );
}

/** The first field error of a refusal, in the server's own words, by field; null when it names none. */
export function fieldError(problem: ApiProblem, field: string): string | null {
  return problem.errors?.[field]?.[0] ?? null;
}

/**
 * A refusal of a publishing action in plain words. The server's titles are plain already; the codes the panel knows more
 * about are said with what to do next. A recipe card naming a recipe the blog no longer has is said as such.
 */
export function refusalWords(problem: ApiProblem): string {
  switch (problem.code) {
    case POST_NOT_READY_CODE:
      return "Something stops this post being published. It's in the list.";
    case POST_NOT_SUBMITTED_CODE:
      return 'This review was already answered. The post is shown as it is now.';
    case POST_SCHEDULED_CODE:
      return 'This post is set to publish later. Cancel its time first.';
    case POST_ALREADY_LIVE_CODE:
      return 'This post is already published, or on its way, so it has no time to set. It is shown as it is now.';
    case POST_NOT_PUBLISHED_CODE:
      return "Readers don't see this post, so there is nothing to take down.";
    case REVIEW_REQUIRED_CODE:
      return 'This blog now asks for posts to be reviewed before they go live. Submit it for review instead.';
    case 'site-role-required':
      return 'Your role on this blog has changed, so nothing was done. Reload the page to see what you can do now.';
  }
  const fields = Object.keys(problem.errors ?? {});
  if (fields.some((field) => field.endsWith('.recipeId'))) {
    return "A recipe card names a recipe that isn't on this blog any more. Take the card out, or choose another recipe.";
  }
  const first = fields.map((field) => problem.errors?.[field]?.[0]).find((message) => !!message);
  return first ?? problem.title;
}
