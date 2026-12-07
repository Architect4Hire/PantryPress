import type { PostReadinessItem } from '../../../core/posts/posts-client';
import { postDetail } from '../post-fixtures.spec-helper';
import {
  addDays,
  isLive,
  isMissed,
  MISSED_AFTER_MS,
  mayRetry,
  missedWords,
  panelMode,
  placeWords,
  refusalWords,
  targetOf,
  timeWords,
  todayIn,
  wallClock,
  whoFixes,
  zoneWords,
} from './publish-panel-state';

const item = (severity: 'blocking' | 'warning'): PostReadinessItem => ({
  code: 'meta-description-missing',
  severity,
  message: 'Words.',
  path: 'metaDescription',
  recipeId: null,
  recipeIssue: null,
});

describe('what the publish panel offers (PP5.18)', () => {
  it('offers an Author submit only while the blog asks for review, and a reviewer approve only for a submitted post', () => {
    const draft = postDetail();
    const submitted = postDetail({ review: 'submitted' });

    expect(panelMode(draft, 'author', true)).toBe('submit');
    expect(panelMode(submitted, 'author', true)).toBe('submit');
    expect(panelMode(draft, 'author', false)).toBe('publish');
    // An Author never approves, even their own submitted post on a blog that no longer asks for review.
    expect(panelMode(submitted, 'author', false)).toBe('publish');
    expect(panelMode(submitted, 'editor', true)).toBe('approve');
    expect(panelMode(submitted, 'owner', false)).toBe('approve');
    expect(panelMode(postDetail({ review: 'returned' }), 'editor', true)).toBe('publish');
  });

  it('takes a post readers see, or soon will, as live', () => {
    expect(isLive('published')).toBe(true);
    expect(isLive('publishing')).toBe(true);
    expect(isLive('scheduled')).toBe(false);
    expect(isLive('unpublished')).toBe(false);
  });

  it('takes a schedule as missed only once its time is more than a little past', () => {
    const at = '2026-11-30T15:00:00Z';
    const post = postDetail({ status: 'scheduled', scheduledAt: at });
    const time = Date.parse(at);

    expect(isMissed(post, time + MISSED_AFTER_MS)).toBe(false);
    expect(isMissed(post, time + MISSED_AFTER_MS + 1)).toBe(true);
    expect(
      isMissed(postDetail({ status: 'publishing', scheduledAt: at }), time + 10 * MISSED_AFTER_MS),
    ).toBe(false);
  });

  it('says why a schedule was missed by what the screen can tell', () => {
    expect(missedWords([item('blocking')], 'author', true)).toMatch(/listed below/);
    expect(missedWords([item('warning')], 'author', true)).toMatch(/which may be why/);
    expect(missedWords([], 'author', false)).toMatch(/Nothing stops it now/);
    expect(missedWords([], 'editor', true)).toMatch(/Nothing stops it now/);
    // No reason while the check has not answered, rather than one that changes as it does.
    expect(missedWords(null, 'editor', true)).toBeNull();
  });
});

describe('where a readiness item is (PP5.13 hand-off)', () => {
  it('places a body path on its top-level block, whatever it points at inside', () => {
    expect(targetOf('body.doc.content[3].attrs.alt')).toEqual({ kind: 'block', index: 3 });
    expect(targetOf('body.doc.content[2].attrs.images[1].mediaId')).toEqual({
      kind: 'block',
      index: 2,
    });
    expect(targetOf('body.doc.content[12].content[0].content[1]')).toEqual({
      kind: 'block',
      index: 12,
    });
    expect(targetOf('content.body.doc.content[1]')).toEqual({ kind: 'block', index: 1 });
    expect(targetOf('body')).toEqual({ kind: 'block', index: 0 });
  });

  it('places a field on its box, and nothing on what has no box here', () => {
    expect(targetOf('metaDescription')).toEqual({ kind: 'field', field: 'metaDescription' });
    expect(targetOf('content.slug')).toEqual({ kind: 'field', field: 'slug' });
    expect(targetOf('title')).toEqual({ kind: 'field', field: 'title' });
    // The byline has a box of its own since PP5.20; who may use it is `whoFixes`, not this.
    expect(targetOf('authorId')).toEqual({ kind: 'field', field: 'authorId' });
    // The post's own images have boxes since PP6.9: the image itself, its photo, and its words all go to it.
    expect(targetOf('featuredImage')).toEqual({ kind: 'field', field: 'featuredImage' });
    expect(targetOf('featuredImage.alt')).toEqual({ kind: 'field', field: 'featuredImage' });
    expect(targetOf('content.pinnableImage.mediaId')).toEqual({
      kind: 'field',
      field: 'pinnableImage',
    });
    expect(placeWords({ kind: 'field', field: 'pinnableImage' })).toBe('Pinterest image');
    expect(targetOf('categoryIds[0]')).toBeNull();
    expect(targetOf(null)).toBeNull();
  });

  it('names each box in words, the byline among them', () => {
    expect(placeWords({ kind: 'field', field: 'authorId' })).toBe("Who it's by");
    expect(placeWords({ kind: 'field', field: 'metaDescription' })).toBe('Search description');
    expect(placeWords({ kind: 'block', index: 2 })).toBe('Part 3 of the post');
  });
});

describe('who can put an item right (PP5.20)', () => {
  it('is somebody else only for the byline, and only for an Author', () => {
    expect(whoFixes('author-missing', 'author')).toBe(
      "An editor or this blog's owner chooses who a post is by.",
    );
    expect(whoFixes('author-missing', 'editor')).toBeNull();
    expect(whoFixes('author-missing', 'owner')).toBeNull();
    // Everything else on the list is the caller's own to put right, whatever their role.
    expect(whoFixes('meta-description-missing', 'author')).toBeNull();
    expect(whoFixes('placeholder-left', 'author')).toBeNull();
    expect(whoFixes(null, 'author')).toBeNull();
  });
});

describe('times in the site zone (PP5.16 hand-off)', () => {
  it('names a zone by its place', () => {
    expect(zoneWords('America/Chicago')).toBe('Chicago time');
    expect(zoneWords('America/Argentina/Buenos_Aires')).toBe('Buenos Aires time');
    expect(zoneWords('UTC')).toBe('UTC');
  });

  it("reads today and a post's time in the site's zone, never the browser's", () => {
    // 03:00 UTC on 1 December is still 30 November in Chicago.
    const now = Date.parse('2026-12-01T03:00:00Z');
    expect(todayIn('America/Chicago', now)).toBe('2026-11-30');
    expect(todayIn('Asia/Tokyo', now)).toBe('2026-12-01');
    expect(wallClock('2027-03-14T08:30:00Z', 'America/Chicago')).toEqual({
      date: '2027-03-14',
      time: '03:30',
    });
  });

  it('counts days across a month and a year', () => {
    expect(addDays('2026-11-30', 1)).toBe('2026-12-01');
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
  });

  it('writes a local time in the site locale', () => {
    // ICU spells the gap before AM as a space or a narrow one, by version.
    expect(timeWords('03:30', 'en-US')).toMatch(/^3:30\sAM$/);
    expect(timeWords('15:05', 'en-GB')).toBe('15:05');
  });
});

describe('a refusal in plain words', () => {
  it('says what to do for the codes the panel knows, and keeps the server title for the rest', () => {
    expect(refusalWords({ status: 409, code: 'post-scheduled', title: 'x' })).toMatch(
      /Cancel its time first/,
    );
    expect(refusalWords({ status: 403, code: 'review-required', title: 'x' })).toMatch(
      /Submit it for review/,
    );
    expect(
      refusalWords({ status: 403, code: 'email-not-verified', title: 'Confirm your address.' }),
    ).toBe('Confirm your address.');
    expect(
      refusalWords({
        status: 400,
        code: 'validation-failed',
        title: 'x',
        errors: { 'body.doc.content[2].attrs.recipeId': ['Not this blog’s.'] },
      }),
    ).toMatch(/recipe that isn't on this blog/);
  });

  it('sends again only what may have been lost on the way', () => {
    expect(mayRetry({ status: 0, code: 'unreachable', title: '' })).toBe(true);
    expect(mayRetry({ status: 503, code: 'unexpected-error', title: '' })).toBe(true);
    expect(mayRetry({ status: 409, code: 'idempotency-key-in-use', title: '' })).toBe(true);
    expect(mayRetry({ status: 409, code: 'post-changed', title: '' })).toBe(false);
    expect(mayRetry({ status: 403, code: 'review-required', title: '' })).toBe(false);
  });
});
