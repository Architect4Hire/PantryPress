import type { ApiProblem, ApiResult } from '../../core/api/api-problem';
import type { PostDraft } from '../../core/posts/post-drafts';
import type { PostContent, PostDetail, PostRevisionRestored } from '../../core/posts/posts-client';
import {
  NEEDS_TITLE,
  PostAutosave,
  RESTORE_TAKEN,
  RETRY_DELAYS_MS,
  SAVE_DELAY_MS,
  STALE_SAVE,
  STALE_SAVE_MS,
} from './post-autosave';
import { EMPTY_FIELDS, fieldsFrom, type PostFields } from './post-form';
import { ACCOUNT, body, POST_ID, postDetail } from './post-fixtures.spec-helper';

type Call =
  | { readonly kind: 'create'; readonly content: PostContent; readonly key: string }
  | {
      readonly kind: 'update';
      readonly version: string;
      readonly content: PostContent;
      readonly key: string;
    }
  | { readonly kind: 'get' | 'restore' }
  | {
      readonly kind: 'restoreRevision';
      readonly revision: string;
      readonly version: string;
      readonly key: string;
    };

class FakePosts {
  readonly calls: Call[] = [];
  readonly answers: (ApiResult<PostDetail> | Promise<ApiResult<PostDetail>>)[] = [];
  latest: PostDetail = postDetail();

  private next(fallback: () => ApiResult<PostDetail>) {
    return Promise.resolve(this.answers.shift() ?? fallback());
  }
  create = (_slug: string, content: PostContent, key: string) => {
    this.calls.push({ kind: 'create', content, key });
    return this.next(() => ({ ok: true, status: 201, value: savedAs(content, 'v1') }));
  };
  update = (_slug: string, _id: string, version: string, content: PostContent, key: string) => {
    this.calls.push({ kind: 'update', version, content, key });
    return this.next(() => ({ ok: true, status: 200, value: savedAs(content, `${version}+`) }));
  };
  get = () => {
    this.calls.push({ kind: 'get' });
    return Promise.resolve({ ok: true as const, status: 200, value: this.latest });
  };
  readonly restoreAnswers: ApiResult<PostRevisionRestored>[] = [];
  restoreRevision = (
    _slug: string,
    _id: string,
    revision: string,
    version: string,
    key: string,
  ): Promise<ApiResult<PostRevisionRestored>> => {
    this.calls.push({ kind: 'restoreRevision', revision, version, key });
    return Promise.resolve(
      this.restoreAnswers.shift() ?? {
        ok: true,
        status: 200,
        value: {
          current: postDetail({ version: `${version}r`, title: 'Old words' }),
          changed: true,
          revision: 'r-new',
          number: 4,
          at: '2026-11-27T10:00:00Z',
          kept: 'r-kept',
        },
      },
    );
  };
  // Since PP5.21 the put-back answers the post as it now stands, its address among it.
  restore = (): Promise<ApiResult<PostDetail>> => {
    this.calls.push({ kind: 'restore' });
    this.latest = { ...this.latest, deletedAt: null };
    return Promise.resolve({ ok: true as const, status: 200, value: this.latest });
  };
}

function savedAs(content: PostContent, version: string): PostDetail {
  return postDetail({
    version,
    title: content.title,
    slug: content.slug ?? 'apple-pie',
    excerpt: content.excerpt,
    body: content.body,
    seoTitle: content.seoTitle,
    metaDescription: content.metaDescription,
    canonicalUrl: content.canonicalUrl,
    categories: content.categoryIds.map((id) => ({ id, name: id, slug: id })),
    tags: content.tagIds.map((id) => ({ id, name: id, slug: id })),
  });
}

class FakeDrafts {
  readonly kept = new Map<string, PostDraft>();
  read = (_a: string, _s: string, id: string | null) => this.kept.get(id ?? 'new') ?? null;
  write = (_a: string, _s: string, id: string | null, draft: PostDraft) => {
    this.kept.set(id ?? 'new', draft);
  };
  remove = (_a: string, _s: string, id: string | null) => {
    this.kept.delete(id ?? 'new');
  };
}

const problem = (status: number, code: string, extra: Partial<ApiProblem> = {}): ApiProblem => ({
  status,
  code,
  title: `${code}.`,
  ...extra,
});

function setUp() {
  const posts = new FakePosts();
  const drafts = new FakeDrafts();
  const created: PostDetail[] = [];
  const signedOut: ApiProblem[] = [];
  let keys = 0;
  let now = Date.parse('2026-11-27T10:00:00Z');
  const autosave = new PostAutosave(
    {
      posts,
      drafts,
      newKey: () => `k${++keys}`,
      signedOut: (p) => signedOut.push(p),
      created: (post) => created.push(post),
      now: () => now,
    },
    ACCOUNT,
    'apple-pie',
  );
  return {
    posts,
    drafts,
    created,
    signedOut,
    autosave,
    later: (ms: number) => (now += ms),
  };
}

const typed = (fields: Partial<PostFields>, from: PostFields = EMPTY_FIELDS): PostFields => ({
  ...from,
  ...fields,
});

/** A draft as this app kept one before the byline was a field of its own (PP5.20). */
const withoutByline = (fields: PostFields): Record<string, unknown> => {
  const kept: Record<string, unknown> = { ...fields };
  delete kept['authorId'];
  return kept;
};

/** What a save sent, for a call that is one. */
const sent = (call: Call | undefined): PostContent => (call as { content: PostContent }).content;

beforeEach(() => vi.useFakeTimers());
afterEach(() => vi.useRealTimers());

describe('the post autosave (PP5.11, PNFR-007)', () => {
  it('makes a new post once it has a title, a pause after the typing, and gives it its address', async () => {
    const { autosave, posts, created, drafts } = setUp();
    autosave.edit(typed({ excerpt: 'Flaky.' }));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 2);
    expect(posts.calls).toEqual([]);
    expect(autosave.view()).toEqual({ state: 'none' });
    expect(drafts.kept.get('new')?.fields).toEqual(expect.objectContaining({ excerpt: 'Flaky.' }));

    autosave.edit(typed({ excerpt: 'Flaky.', title: 'Apple pie' }));
    expect(autosave.view().state).toBe('pending');
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS - 1);
    expect(posts.calls).toEqual([]);
    await vi.advanceTimersByTimeAsync(1);

    expect(posts.calls).toEqual([
      {
        kind: 'create',
        key: 'k1',
        content: expect.objectContaining({ title: 'Apple pie', slug: null }),
      },
    ]);
    expect(created.map((post) => post.id)).toEqual([POST_ID]);
    expect(autosave.fields().slug).toBe('apple-pie');
    expect(autosave.view()).toEqual({ state: 'saved' });
    expect(drafts.kept.size).toBe(0);
  });

  it('sends one save at a time, the next with the version the last answered', async () => {
    const { autosave, posts } = setUp();
    let land: (value: ApiResult<PostDetail>) => void = () => undefined;
    posts.answers.push(new Promise((resolve) => (land = resolve)));
    autosave.startWith(postDetail());
    autosave.edit(typed({ excerpt: 'One' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    autosave.edit(typed({ excerpt: 'Two' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 3);
    expect(posts.calls).toHaveLength(1);

    land({ ok: true, status: 200, value: postDetail({ version: 'v2', excerpt: 'One' }) });
    await vi.advanceTimersByTimeAsync(0);
    await vi.advanceTimersByTimeAsync(0);

    expect(posts.calls).toEqual([
      expect.objectContaining({ kind: 'update', version: 'AAAAAAAAB9A=', key: 'k1' }),
      expect.objectContaining({ kind: 'update', version: 'v2', key: 'k2' }),
    ]);
    const last = posts.calls[1] as { content: PostContent };
    expect(last.content.excerpt).toBe('Two');
  });

  it('sends a save that got no answer again exactly, before anything newer', async () => {
    const { autosave, posts } = setUp();
    posts.answers.push({ ok: false, problem: problem(0, 'unreachable') });
    autosave.startWith(postDetail());
    autosave.edit(typed({ excerpt: 'One' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(autosave.view().state).toBe('retrying');
    autosave.edit(typed({ excerpt: 'Two' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(RETRY_DELAYS_MS[0]);
    await vi.advanceTimersByTimeAsync(0);

    expect(posts.calls.slice(0, 2)).toEqual([posts.calls[0], posts.calls[0]]);
    expect((posts.calls[2] as { content: PostContent }).content.excerpt).toBe('Two');
  });

  it('never overwrites a post changed elsewhere: keeps my edits over it, or takes it', async () => {
    const { autosave, posts } = setUp();
    posts.answers.push({ ok: false, problem: problem(409, 'post-changed') });
    autosave.startWith(postDetail());
    autosave.edit(typed({ excerpt: 'Mine' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(autosave.stop()).toBe('changed');
    expect(autosave.view()).toEqual({
      state: 'failed',
      detail: 'Your changes are kept on this device.',
    });

    posts.latest = postDetail({ version: 'v9', title: 'Their title', excerpt: 'Theirs' });
    await autosave.keepMine();
    await vi.advanceTimersByTimeAsync(0);

    const save = posts.calls.at(-1) as { version: string; content: PostContent };
    expect(save.version).toBe('v9');
    expect(save.content.title).toBe('Their title');
    expect(save.content.excerpt).toBe('Mine');
  });

  it('takes the newer copy with an undo that brings my edits back', async () => {
    const { autosave, posts } = setUp();
    posts.answers.push({ ok: false, problem: problem(409, 'post-changed') });
    autosave.startWith(postDetail());
    autosave.edit(typed({ excerpt: 'Mine' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    posts.latest = postDetail({ version: 'v9', excerpt: 'Theirs' });

    const kept = await autosave.useSaved();
    expect(autosave.fields().excerpt).toBe('Theirs');
    expect(autosave.stop()).toBeNull();

    autosave.bringBack(kept!);
    expect(autosave.fields().excerpt).toBe('Mine');
    expect(autosave.stop()).toBe('changed');
  });

  it('holds a post in the trash until it is put back, then saves what was kept', async () => {
    const { autosave, posts } = setUp();
    posts.latest = postDetail({ deletedAt: '2026-11-27T09:00:00Z' });
    autosave.startWith(posts.latest);
    expect(autosave.stop()).toBe('deleted');
    autosave.edit(typed({ excerpt: 'Back' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 2);
    expect(posts.calls).toEqual([]);

    expect(await autosave.restore()).toBe(true);
    await vi.advanceTimersByTimeAsync(0);
    expect(posts.calls.map((call) => call.kind)).toEqual(['restore', 'get', 'update']);
  });

  it('picks up a draft kept here: sent on its own version, held on another', async () => {
    const first = setUp();
    first.drafts.kept.set(POST_ID, {
      postId: POST_ID,
      baseVersion: 'AAAAAAAAB9A=',
      fields: typed({ excerpt: 'Kept' }, fieldsFrom(postDetail())) as unknown as Record<
        string,
        unknown
      >,
      edited: ['excerpt'],
      outstanding: null,
    });
    expect(first.autosave.startWith(postDetail())).toBe(true);
    await vi.advanceTimersByTimeAsync(0);
    expect(first.posts.calls).toHaveLength(1);

    const second = setUp();
    second.drafts.kept.set(POST_ID, { ...first.drafts.kept.get(POST_ID)!, baseVersion: 'old' });
    second.drafts.kept.set(POST_ID, {
      postId: POST_ID,
      baseVersion: 'old',
      fields: typed({ excerpt: 'Kept' }, fieldsFrom(postDetail())) as unknown as Record<
        string,
        unknown
      >,
      edited: ['excerpt'],
      outstanding: null,
    });
    second.autosave.startWith(postDetail());
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(second.autosave.stop()).toBe('changed');
    expect(second.posts.calls).toEqual([]);
  });

  it("keeps the post's own writer for a draft kept before the byline was a field (PP5.20)", async () => {
    const { autosave, posts, drafts } = setUp();
    const post = postDetail({ authorId: 'someone-else', authorName: 'Sam Crumb' });
    // A draft written by the app as it was before PP5.20: every field but the byline.
    const older = withoutByline(typed({ excerpt: 'Kept' }, fieldsFrom(post)));
    drafts.kept.set(POST_ID, {
      postId: POST_ID,
      baseVersion: post.version,
      fields: older,
      edited: ['excerpt'],
      outstanding: null,
    });

    expect(autosave.startWith(post)).toBe(true);
    expect(autosave.fields().authorId).toBe('someone-else');
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);

    // The byline goes back as it stands; nothing here clears it.
    expect(sent(posts.calls.at(-1)).authorId).toBe('someone-else');
  });

  // PP6.1b: a draft kept before the images existed holds none, and its save would clear the post's: it takes the post's.
  it("keeps the post's own images for a draft kept before the images were fields (PP6.1b)", async () => {
    const { autosave, posts, drafts } = setUp();
    const featuredImage = { mediaId: 'm1', alt: 'A slice' };
    const pinnableImage = { mediaId: 'm2', alt: 'Pin it' };
    const post = postDetail({ featuredImage, pinnableImage });
    const older = typed({ excerpt: 'Kept' }, fieldsFrom(post)) as unknown as Record<
      string,
      unknown
    >;
    delete older['featuredImage'];
    delete older['pinnableImage'];
    drafts.kept.set(POST_ID, {
      postId: POST_ID,
      baseVersion: post.version,
      fields: older,
      edited: ['excerpt'],
      outstanding: null,
    });

    expect(autosave.startWith(post)).toBe(true);
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);

    expect(sent(posts.calls.at(-1))).toEqual(
      expect.objectContaining({ excerpt: 'Kept', featuredImage, pinnableImage }),
    );
  });

  it('takes the writer the server settled on for a new post (PP5.20)', async () => {
    const { autosave, posts } = setUp();
    autosave.edit(typed({ title: 'Apple pie' }));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);

    // A new post names nobody, so it is its maker's (PP5.6), and the form holds that writer from now on.
    expect(sent(posts.calls[0]).authorId).toBeNull();
    expect(autosave.fields().authorId).toBe(ACCOUNT);
    expect(autosave.hasEdits()).toBe(false);

    autosave.edit(typed({ title: 'Apple pie', excerpt: 'Flaky.' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(sent(posts.calls.at(-1)).authorId).toBe(ACCOUNT);
  });

  it('lets go of a kept save older than the server remembers its key, and says so', () => {
    const { autosave, drafts, later } = setUp();
    drafts.kept.set('new', {
      postId: null,
      baseVersion: null,
      fields: typed({ title: 'Pie' }) as unknown as Record<string, unknown>,
      edited: ['title'],
      outstanding: {
        key: 'old',
        version: null,
        content: { ...({} as PostContent) },
        sentAt: '2026-11-27T10:00:00Z',
      },
    });
    later(STALE_SAVE_MS + 1);

    autosave.startNew();
    expect(autosave.refusal()).toBe(STALE_SAVE);
  });

  it('places refusals on their boxes, keeps a title, and sends a lost session to sign in', async () => {
    const { autosave, posts, signedOut } = setUp();
    autosave.startWith(postDetail());
    autosave.edit(typed({ title: '  ' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(posts.calls).toEqual([]);
    expect(autosave.errors().slots.title).toBe(NEEDS_TITLE);

    posts.answers.push(
      {
        ok: false,
        problem: problem(400, 'validation-failed', {
          errors: { 'content.slug': ['Bad address.'] },
        }),
      },
      { ok: false, problem: problem(409, 'post-slug-taken') },
      { ok: false, problem: problem(401, 'session-ended') },
    );
    autosave.edit(typed({ title: 'Pie', slug: 'Bad' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(autosave.errors().slots.slug).toBe('Bad address.');
    expect(autosave.view()).toEqual({ state: 'failed', detail: "Fix what's marked below." });

    autosave.edit(typed({ slug: 'taken' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(autosave.errors().slots.slug).toBe('post-slug-taken.');

    autosave.edit(typed({ slug: 'free', body: body('More') }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(signedOut).toHaveLength(1);
  });

  it('saves now on leaving, and starts nothing after', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    autosave.edit(typed({ excerpt: 'Last words' }, autosave.fields()));
    autosave.leave();
    await vi.advanceTimersByTimeAsync(0);
    expect(posts.calls).toHaveLength(1);

    autosave.edit(typed({ excerpt: 'After' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 2);
    expect(posts.calls).toHaveLength(1);
  });

  // PP5.22: the screen has just put the post in the trash, so saving stops here as the next save's own answer would stop
  // it - and every word typed waits on this device for the put-back to save over the post.
  it('stops saving when the post is put in the trash from this screen, and keeps the words', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    autosave.edit(typed({ excerpt: 'Kept here' }, autosave.fields()));

    autosave.trashed();
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 2);

    expect(autosave.stop()).toBe('deleted');
    expect(posts.calls).toHaveLength(0);
    expect(autosave.fields().excerpt).toBe('Kept here');
    expect(autosave.hasEdits()).toBe(true);

    // Putting it back saves them over the post, in one save.
    posts.latest = postDetail();
    expect(await autosave.restore()).toBe(true);
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(autosave.stop()).toBeNull();
    expect(posts.calls.map((call) => call.kind)).toEqual(['restore', 'get', 'update']);
  });

  // Nothing to stop: a post that has not been saved yet has no row to put in the trash.
  it('ignores a trashing before the post exists', () => {
    const { autosave } = setUp();
    autosave.trashed();
    expect(autosave.stop()).toBeNull();
  });

  it('says another post must move when putting this one back finds its address taken', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail({ deletedAt: '2026-11-27T09:00:00Z' }));
    posts.restore = () => {
      posts.calls.push({ kind: 'restore' });
      return Promise.resolve({ ok: false as const, problem: problem(409, 'post-slug-taken') });
    };

    expect(await autosave.restore()).toBe(false);
    expect(autosave.refusal()).toBe(RESTORE_TAKEN);
    expect(autosave.errors().slots.slug).toBeUndefined();
    expect(autosave.stop()).toBe('deleted');
  });

  it('reads the post again after a save that landed with an answer it could not read', async () => {
    const { autosave, posts } = setUp();
    posts.answers.push({ ok: false, problem: problem(200, 'unexpected-error') });
    posts.latest = postDetail({ version: 'v7', excerpt: 'Landed' });
    autosave.startWith(postDetail());
    autosave.edit(typed({ excerpt: 'Landed' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    await vi.advanceTimersByTimeAsync(0);

    expect(posts.calls.map((call) => call.kind)).toEqual(['update', 'get']);
    expect(autosave.base()?.version).toBe('v7');
    expect(autosave.view()).toEqual({ state: 'saved' });
  });

  it('keeps the address for a blank box, trims one typed with spaces, and saves each once', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    autosave.edit(typed({ slug: '   ' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 3);
    expect(posts.calls).toEqual([]);

    autosave.edit(typed({ slug: ' pie-two ' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 3);
    expect(posts.calls).toHaveLength(1);
    expect((posts.calls[0] as { content: PostContent }).content.slug).toBe('pie-two');
  });
});

describe('putting a version back (PP5.12, POST-003)', () => {
  it('saves what is waiting first, then puts the version back at the version that save answered', async () => {
    const { autosave, posts, drafts } = setUp();
    autosave.startWith(postDetail());
    autosave.edit(typed({ excerpt: 'Typed just now' }, autosave.fields()));

    const pending = autosave.restoreVersion('r-3', () => 'restore-key');
    await vi.advanceTimersByTimeAsync(100);
    const outcome = await pending;

    expect(posts.calls).toEqual([
      expect.objectContaining({ kind: 'update', version: 'AAAAAAAAB9A=' }),
      { kind: 'restoreRevision', revision: 'r-3', version: 'AAAAAAAAB9A=+', key: 'restore-key' },
    ]);
    expect(outcome.kind).toBe('restored');
    // The answer is where saving carries on from: its version, its words, and nothing left waiting here.
    expect(autosave.base()?.version).toBe('AAAAAAAAB9A=+r');
    expect(autosave.fields().title).toBe('Old words');
    expect(autosave.hasEdits()).toBe(false);
    expect(autosave.view()).toEqual({ state: 'saved' });
    expect(drafts.kept.size).toBe(0);

    // The next edit is saved at the restored version.
    autosave.edit(typed({ excerpt: 'After' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(posts.calls[2]).toEqual(
      expect.objectContaining({ kind: 'update', version: 'AAAAAAAAB9A=+r' }),
    );
  });

  it('puts nothing back while an edit here cannot be saved', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    posts.answers.push({
      ok: false,
      problem: problem(400, 'validation-failed', { errors: { 'content.excerpt': ['Too long.'] } }),
    });
    autosave.edit(typed({ excerpt: 'x'.repeat(5) }, autosave.fields()));

    const pending = autosave.restoreVersion('r-3', () => 'k');
    await vi.advanceTimersByTimeAsync(100);

    expect(await pending).toEqual({ kind: 'unsaved', needsFixing: true });
    expect(posts.calls.map((call) => call.kind)).toEqual(['update']);
  });

  it('asks nothing while saving has stopped', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail({ deletedAt: '2026-11-27T09:00:00Z' }));

    expect(await autosave.restoreVersion('r-3', () => 'k')).toEqual({ kind: 'stopped' });
    expect(posts.calls).toEqual([]);
  });

  it('shows the newest copy when the post changed somewhere else, and puts nothing back', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    posts.restoreAnswers.push({ ok: false, problem: problem(409, 'post-changed') });
    posts.latest = postDetail({ version: 'v9', title: 'Changed elsewhere' });

    expect(await autosave.restoreVersion('r-3', () => 'k')).toEqual({ kind: 'changed' });
    expect(autosave.base()?.version).toBe('v9');
    expect(autosave.fields().title).toBe('Changed elsewhere');
    expect(autosave.stop()).toBeNull();
  });

  it('stops saving for a post in the trash', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    posts.restoreAnswers.push({ ok: false, problem: problem(409, 'post-deleted') });

    expect(await autosave.restoreVersion('r-3', () => 'k')).toEqual({ kind: 'stopped' });
    expect(autosave.stop()).toBe('deleted');
  });

  it('says an unanswered request may be sent again, and changes nothing here', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    posts.restoreAnswers.push({ ok: false, problem: problem(0, 'unreachable') });
    posts.restoreAnswers.push({ ok: false, problem: problem(400, 'validation-failed') });

    expect(await autosave.restoreVersion('r-3', () => 'k')).toEqual(
      expect.objectContaining({ kind: 'failed', again: true }),
    );
    expect(await autosave.restoreVersion('r-3', () => 'k')).toEqual(
      expect.objectContaining({ kind: 'failed', again: false }),
    );
    expect(autosave.base()?.version).toBe('AAAAAAAAB9A=');
  });

  it('sends a session that ended to sign in', async () => {
    const { autosave, posts, signedOut } = setUp();
    autosave.startWith(postDetail());
    posts.restoreAnswers.push({ ok: false, problem: problem(401, 'session-ended') });

    await autosave.restoreVersion('r-3', () => 'k');

    expect(signedOut.map((p) => p.code)).toEqual(['session-ended']);
  });

  it('asks for the key of the version it sends, so a request that moved never reuses one', async () => {
    const { autosave } = setUp();
    autosave.startWith(postDetail());
    const asked: string[] = [];

    await autosave.restoreVersion('r-3', (version) => {
      asked.push(version);
      return `key-for-${version}`;
    });

    expect(asked).toEqual(['AAAAAAAAB9A=']);
  });

  it('keeps what was typed while a version was being put back, and saves it next', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    let land: (value: ApiResult<PostRevisionRestored>) => void = () => undefined;
    posts.restoreRevision = (_s, _i, revision, version, key) => {
      posts.calls.push({ kind: 'restoreRevision', revision, version, key });
      return new Promise((resolve) => (land = resolve));
    };

    const pending = autosave.restoreVersion('r-3', () => 'k');
    await vi.advanceTimersByTimeAsync(0);
    autosave.edit(typed({ excerpt: 'Typed meanwhile' }, autosave.fields()));
    land({
      ok: true,
      status: 200,
      value: {
        current: postDetail({ version: 'vr', title: 'Old words' }),
        changed: true,
        revision: 'r-new',
        number: 4,
        at: '2026-11-27T10:00:00Z',
        kept: 'r-kept',
      },
    });
    await pending;

    expect(autosave.fields()).toEqual(
      expect.objectContaining({ title: 'Old words', excerpt: 'Typed meanwhile' }),
    );
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(posts.calls.at(-1)).toEqual(expect.objectContaining({ kind: 'update', version: 'vr' }));
  });
});

describe('a versioned action on the post (PP5.18)', () => {
  it('saves what is waiting, acts at the version that save answered, and carries on from the answer', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    autosave.edit(typed({ excerpt: 'Typed just now' }, autosave.fields()));
    const asked: { version: string; key: string }[] = [];

    const pending = autosave.act(
      (version) => `publish-${version}`,
      (post, key) => {
        asked.push({ version: post.version, key });
        // Typed while the publish was on its way: kept over its answer, and saved next.
        autosave.edit(typed({ seoTitle: 'Pie' }, autosave.fields()));
        return Promise.resolve({
          ok: true as const,
          status: 200,
          value: {
            current: { ...savedAs(contentOfLast(posts), 'v-pub'), status: 'publishing' as const },
          },
        });
      },
    );
    await vi.advanceTimersByTimeAsync(100);
    const outcome = await pending;

    expect(asked).toEqual([{ version: 'AAAAAAAAB9A=+', key: 'publish-AAAAAAAAB9A=+' }]);
    expect(outcome.kind).toBe('done');
    expect(autosave.base()?.status).toBe('publishing');
    expect(autosave.base()?.version).toBe('v-pub');
    expect(autosave.fields().seoTitle).toBe('Pie');
    expect(autosave.fields().excerpt).toBe('Typed just now');

    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    expect(posts.calls[posts.calls.length - 1]).toEqual(
      expect.objectContaining({ kind: 'update', version: 'v-pub' }),
    );
  });

  it('answers a refusal for the caller to word, and a lost answer as one to send again', async () => {
    const { autosave } = setUp();
    autosave.startWith(postDetail());
    const refused = await autosave.act(
      () => 'k',
      () => Promise.resolve({ ok: false as const, problem: problem(409, 'post-not-ready') }),
    );
    const lost = await autosave.act(
      () => 'k',
      () => Promise.resolve({ ok: false as const, problem: problem(0, 'unreachable') }),
    );

    expect(refused).toEqual({
      kind: 'failed',
      problem: problem(409, 'post-not-ready'),
      again: false,
    });
    expect(lost).toEqual({ kind: 'failed', problem: problem(0, 'unreachable'), again: true });
    expect(autosave.base()?.version).toBe('AAAAAAAAB9A=');
  });

  it('never lays typed words over words someone else changed meanwhile: it stops, and asks', async () => {
    const { autosave, posts, drafts } = setUp();
    autosave.startWith(postDetail());
    posts.latest = postDetail({ version: 'v-other', title: 'Their title' });

    const outcome = await autosave.act(
      () => 'k',
      () => {
        autosave.edit(typed({ excerpt: 'Typed meanwhile' }, autosave.fields()));
        return Promise.resolve({ ok: false as const, problem: problem(409, 'post-changed') });
      },
    );

    expect(outcome).toEqual({ kind: 'stopped' });
    expect(autosave.stop()).toBe('changed');
    expect(autosave.fields().excerpt).toBe('Typed meanwhile');
    // Kept against the version it was typed on, so a reload asks too.
    expect(drafts.kept.get(POST_ID)?.baseVersion).toBe('AAAAAAAAB9A=');
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 2);
    expect(posts.calls.map((call) => call.kind)).toEqual(['get']);
  });

  it('keeps typed words over a copy only the status of which moved', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    posts.latest = postDetail({ version: 'v-worker', status: 'publishing' });

    const outcome = await autosave.act(
      () => 'k',
      () => {
        autosave.edit(typed({ excerpt: 'Typed meanwhile' }, autosave.fields()));
        return Promise.resolve({ ok: false as const, problem: problem(409, 'post-changed') });
      },
    );
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);

    expect(outcome).toEqual({ kind: 'changed' });
    expect(posts.calls.at(-1)).toEqual(
      expect.objectContaining({ kind: 'update', version: 'v-worker' }),
    );
    expect(autosave.fields().excerpt).toBe('Typed meanwhile');
  });

  it('holds a save while an action is on its way, and sends it after a refusal', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    let refuse: () => void = () => undefined;
    const pending = autosave.act(
      () => 'k',
      () =>
        new Promise((resolve) => {
          refuse = () => resolve({ ok: false, problem: problem(409, 'post-not-ready') });
        }),
    );
    await vi.advanceTimersByTimeAsync(0);
    autosave.edit(typed({ excerpt: 'Typed meanwhile' }, autosave.fields()));
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS * 2);
    expect(posts.calls).toEqual([]);

    refuse();
    await pending;
    await vi.advanceTimersByTimeAsync(0);
    expect(posts.calls).toEqual([
      expect.objectContaining({ kind: 'update', version: 'AAAAAAAAB9A=' }),
    ]);
  });

  it('saves what was typed even when the screen is left while the action is on its way', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    let answer: () => void = () => undefined;
    const pending = autosave.act(
      () => 'k',
      () =>
        new Promise<ApiResult<{ current: PostDetail }>>((resolve) => {
          answer = () =>
            resolve({
              ok: true,
              status: 200,
              value: { current: postDetail({ version: 'v-pub' }) },
            });
        }),
    );
    await vi.advanceTimersByTimeAsync(0);
    autosave.edit(typed({ excerpt: 'Typed meanwhile' }, autosave.fields()));
    autosave.leave();
    answer();
    await pending;
    await vi.advanceTimersByTimeAsync(0);

    expect(posts.calls).toEqual([expect.objectContaining({ kind: 'update', version: 'v-pub' })]);
  });

  it('takes an answer it cannot read as landed, and carries on from the post read again', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    posts.latest = postDetail({ version: 'v-landed', status: 'publishing' });

    const outcome = await autosave.act(
      () => 'k',
      () => Promise.resolve({ ok: false as const, problem: problem(200, 'unexpected-error') }),
    );

    expect(outcome).toEqual({ kind: 'landed' });
    expect(autosave.base()?.version).toBe('v-landed');
  });

  it('reads the post again when someone else answered for it, keeping what was typed here', async () => {
    const { autosave, posts } = setUp();
    autosave.startWith(postDetail());
    posts.latest = postDetail({ version: 'v-approved', status: 'publishing', review: 'none' });

    await autosave.refresh();

    expect(autosave.base()?.version).toBe('v-approved');
    expect(autosave.stop()).toBeNull();
  });
});

const CONTENT_NONE: PostContent = {
  title: 'Apple pie',
  slug: 'apple-pie',
  excerpt: 'Typed just now',
  body: body('A deep-dish pie.'),
  authorId: ACCOUNT,
  seoTitle: null,
  metaDescription: null,
  canonicalUrl: null,
  featuredImage: null,
  pinnableImage: null,
  categoryIds: [],
  tagIds: [],
};

function contentOfLast(posts: FakePosts): PostContent {
  const last = [...posts.calls].reverse().find((call) => call.kind === 'update');
  return last !== undefined && last.kind === 'update' ? last.content : CONTENT_NONE;
}
