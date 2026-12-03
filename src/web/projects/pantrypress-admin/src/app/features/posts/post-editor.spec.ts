import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PpToaster } from '@pantrypress/ui';
import axe from 'axe-core';
import type { ApiResult } from '../../core/api/api-problem';
import { DocumentLoad } from '../../core/navigation/document-load';
import {
  type PostAuthor,
  type PostChanged,
  type PostContent,
  type PostDetail,
  type PostPublished,
  type PostPutBackAddress,
  type PostReadiness,
  type PostReadinessItem,
  type PostRevisionComparison,
  type PostRevisionPage,
  type PostRevisionRestored,
  type PostScheduled,
  PostsClient,
  type PostSummaryPage,
  type PostTerm,
} from '../../core/posts/posts-client';
import { RecipesClient } from '../../core/recipes/recipes-client';
import { AccountClient } from '../../core/session/account-client';
import { SessionClient, type SessionView } from '../../core/session/session-client';
import { type SiteDetail, SitesClient } from '../../core/sites/sites-client';
import dashboardRoutes from '../dashboard/dashboard.routes';
import { BLOCK_EDITOR_LOADER } from './editor/block-editor';
import { buildBlockEditor } from './editor/block-editor-engine';
import { SAVE_DELAY_MS } from './post-autosave';
import { ACCOUNT, POST_ID, postDetail } from './post-fixtures.spec-helper';

/** Two more of the blog's people: one who has set a name, one who has not (PP5.19b). */
const SAM = '3c2d1e0f-9a8b-4c7d-8e6f-5a4b3c2d1e0f';
const NAMELESS_ID = '1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d';

@Component({ template: '<p>Sign in</p>' })
class SignInStandIn {}

const VIEW: SessionView = {
  stage: 'complete',
  accountId: ACCOUNT,
  email: 'cook@example.test',
  emailVerified: true,
  secondFactorVerified: false,
};

const APPLE: SiteDetail = {
  slug: 'apple-pie',
  name: 'Apple Pie Club',
  tagline: '',
  status: 'live',
  role: 'editor',
  host: 'apple-pie.pantrypress.app',
  timeZone: 'America/Chicago',
  reviewRequired: false,
  locale: 'en-US',
  createdAt: '2026-10-01T12:00:00Z',
};

const term = (id: string, kind: 'category' | 'tag', name: string): PostTerm => ({
  id,
  version: 'v',
  kind,
  name,
  slug: name.toLowerCase(),
  description: null,
});

type Answer<T> = ApiResult<T> | Promise<ApiResult<T>>;

/** What the publish panel asked, in order, beside the saves: the order is the point (PP5.18). */
interface Asked {
  readonly kind: string;
  readonly version?: string;
  readonly key?: string;
  readonly body?: Readonly<Record<string, string>>;
}

const READY: PostReadiness = { postId: POST_ID, version: 'v', ready: true, items: [] };

const readinessItem = (changes: Partial<PostReadinessItem> = {}): PostReadinessItem => ({
  code: 'meta-description-missing',
  severity: 'warning',
  message: 'Add a description for search results.',
  path: 'metaDescription',
  recipeId: null,
  recipeIssue: null,
  ...changes,
});

class FakePosts {
  readonly saves: {
    kind: 'create' | 'update';
    version?: string;
    content: PostContent;
    key: string;
  }[] = [];
  readonly answers: Answer<PostDetail>[] = [];
  getAnswer: ApiResult<PostDetail> = { ok: true, status: 200, value: postDetail() };
  listAnswer: ApiResult<PostSummaryPage> = {
    ok: true,
    status: 200,
    value: { items: [], nextCursor: null },
  };
  categories: PostTerm[] = [term('c1', 'category', 'Dessert'), term('c2', 'category', 'Fall')];
  tags: PostTerm[] = [];
  /** Who the blog's posts may be by (PP5.19), in the order the route gives: no order at all. */
  writers: PostAuthor[] = [
    { id: NAMELESS_ID, name: null },
    { id: SAM, name: 'Sam Crumb' },
    { id: ACCOUNT, name: 'Robin Baker' },
  ];
  writerAnswers: ApiResult<readonly PostAuthor[]>[] = [];
  writerReads = 0;
  restored = 0;
  readonly versionRestores: { revision: string; version: string; key: string }[] = [];
  restoreAnswers: ApiResult<PostRevisionRestored>[] = [];
  /** Saves and publishing calls together, in the order they were made. */
  readonly log: Asked[] = [];
  readinessAnswers: ApiResult<PostReadiness>[] = [];
  readonly actionAnswers: ApiResult<unknown>[] = [];
  readonly asked = (entry: Asked) => this.log.push(entry);
  /** Holds the next action or save's answer until it is let go: what a slow network does. */
  hold: Promise<void> | null = null;
  readonly slugs = new Set<string>();
  readiness = (slug: string): Promise<ApiResult<PostReadiness>> => {
    this.slugs.add(slug);
    this.asked({ kind: 'readiness' });
    const answer = this.readinessAnswers.shift() ?? {
      ok: true as const,
      status: 200,
      value: READY,
    };
    // The check is of the post as it stands on the server, and says which save that is.
    const version = this.getAnswer.ok ? this.getAnswer.value.version : 'v';
    return Promise.resolve(answer.ok ? { ...answer, value: { ...answer.value, version } } : answer);
  };
  publish = (
    slug: string,
    _id: string,
    version: string,
    key: string,
    action: 'publish' | 'approve' = 'publish',
  ): Promise<ApiResult<PostPublished>> => {
    this.slugs.add(slug);
    this.asked({ kind: action, version, key });
    return this.answer<PostPublished>({
      current: postDetail({
        version: `${version}p`,
        status:
          this.getAnswer.ok && this.getAnswer.value.status === 'published'
            ? 'published'
            : 'publishing',
        firstPublishedAt: '2026-11-30T12:00:00Z',
        review: 'none',
      }),
      changed: true,
      revision: 'pub-1',
      number: 5,
      at: '2026-11-30T12:00:00Z',
    });
  };
  act = (
    _slug: string,
    _id: string,
    action: 'unpublish' | 'unschedule' | 'submit',
    version: string,
    key: string,
  ): Promise<ApiResult<PostChanged>> => {
    this.asked({ kind: action, version, key });
    const current =
      action === 'unpublish'
        ? postDetail({ version: `${version}u`, status: 'unpublished' })
        : action === 'unschedule'
          ? postDetail({ version: `${version}c`, status: 'draft', scheduledAt: null })
          : postDetail({
              version: `${version}s`,
              review: 'submitted',
              reviewChangedAt: '2026-11-30T12:00:00Z',
            });
    return this.answer<PostChanged>({ current, changed: true });
  };
  schedule = (
    _slug: string,
    _id: string,
    version: string,
    date: string,
    time: string,
    key: string,
  ): Promise<ApiResult<PostScheduled>> => {
    this.asked({ kind: 'schedule', version, key, body: { date, time } });
    return this.answer<PostScheduled>({
      current: postDetail({
        version: `${version}t`,
        status: 'scheduled',
        scheduledAt: '2027-03-14T08:30:00Z',
      }),
      changed: true,
      scheduledAt: '2027-03-14T08:30:00Z',
      timeZone: 'America/Chicago',
      localDate: date,
      localTime: time === '02:30' ? '03:30' : time,
    });
  };
  sendBack = (
    _slug: string,
    _id: string,
    version: string,
    note: string,
    key: string,
  ): Promise<ApiResult<PostChanged>> => {
    this.asked({ kind: 'return', version, key, body: { note } });
    return this.answer<PostChanged>({
      current: postDetail({ version: `${version}b`, review: 'returned', reviewNote: note }),
      changed: true,
    });
  };
  private async answer<T extends { readonly current: PostDetail }>(
    value: T,
  ): Promise<ApiResult<T>> {
    const refused = this.actionAnswers.shift() as ApiResult<T> | undefined;
    const held = this.hold;
    this.hold = null;
    await held;
    if (refused !== undefined) {
      return refused;
    }
    this.stands(value.current);
    return { ok: true, status: 200, value };
  }
  /** The post the server holds from now on, for its next read. */
  private stands(post: PostDetail): PostDetail {
    this.getAnswer = { ok: true, status: 200, value: post };
    return post;
  }
  history = (): Promise<ApiResult<PostRevisionPage>> =>
    Promise.resolve({
      ok: true as const,
      status: 200,
      value: {
        items: [
          { id: 'r4', number: 4, kind: 'draft' as const, at: '2026-11-26T12:30:00Z' },
          { id: 'r3', number: 3, kind: 'draft' as const, at: '2026-11-26T12:00:00Z' },
        ],
        nextCursor: null,
      },
    });
  compare = (): Promise<ApiResult<PostRevisionComparison>> =>
    Promise.resolve({
      ok: true,
      status: 200,
      value: {
        from: { revision: 'r3', number: 3, at: '2026-11-26T12:00:00Z' },
        to: { revision: null, number: null, at: '2026-11-26T12:30:00Z' },
        fields: [{ field: 'title', from: 'Apple tart', to: 'Apple pie', changed: true }],
        blocks: [],
      },
    });
  restoreRevision = (
    _slug: string,
    _id: string,
    revision: string,
    version: string,
    key: string,
  ): Promise<ApiResult<PostRevisionRestored>> => {
    this.versionRestores.push({ revision, version, key });
    return Promise.resolve(
      this.restoreAnswers.shift() ?? {
        ok: true,
        status: 200,
        value: {
          current: postDetail({
            version: `${version}r`,
            title: revision === 'r3' ? 'Apple tart' : 'Apple pie',
          }),
          changed: true,
          revision: `after-${revision}`,
          number: 6,
          at: '2026-11-26T12:40:00Z',
          kept: revision === 'r3' ? 'r5' : 'r7',
        },
      },
    );
  };

  readonly listed: unknown[] = [];
  list = (_slug: string, options: unknown = {}) => {
    this.listed.push(options);
    return Promise.resolve(this.listAnswer);
  };
  reads = 0;
  get = () => {
    this.reads++;
    return Promise.resolve(this.getAnswer);
  };
  create = (_slug: string, content: PostContent, key: string) => {
    this.saves.push({ kind: 'create', content, key });
    return Promise.resolve(
      this.answers.shift() ?? { ok: true as const, status: 201, value: this.echo(content, 'v1') },
    );
  };
  update = (_slug: string, _id: string, version: string, content: PostContent, key: string) => {
    this.saves.push({ kind: 'update', version, content, key });
    this.asked({ kind: 'update', version, key });
    return Promise.resolve(
      this.answers.shift() ?? {
        ok: true as const,
        status: 200,
        value: this.stands(this.echo(content, `${version}+`)),
      },
    );
  };
  /** What each put-back asked for the address (PP5.21): nothing, or `{ derive: true }`. */
  readonly putBacks: (PostPutBackAddress | undefined)[] = [];
  putBackAnswers: ApiResult<PostDetail>[] = [];
  /** The post the put-back answers with, which is where the post then is. */
  putBackTo: PostDetail = postDetail({ deletedAt: null });
  readonly deletes: { id: string; key: string }[] = [];
  deleteAnswers: ApiResult<void>[] = [];
  restore = (_slug: string, _id: string, _key: string, address?: PostPutBackAddress) => {
    this.restored++;
    this.putBacks.push(address);
    const answer = this.putBackAnswers.shift();
    if (answer !== undefined) {
      return Promise.resolve(answer);
    }
    this.getAnswer = { ok: true, status: 200, value: this.putBackTo };
    return Promise.resolve({ ok: true as const, status: 200, value: this.putBackTo });
  };
  delete = (_slug: string, id: string, key: string) => {
    this.deletes.push({ id, key });
    const answer = this.deleteAnswers.shift();
    if (answer !== undefined) {
      return Promise.resolve(answer);
    }
    this.getAnswer = {
      ok: true,
      status: 200,
      value: postDetail({ deletedAt: '2026-11-27T09:00:00Z' }),
    };
    return Promise.resolve({ ok: true as const, status: 204, value: undefined });
  };
  allPostAuthors = (): Promise<ApiResult<readonly PostAuthor[]>> => {
    this.writerReads++;
    return Promise.resolve(
      this.writerAnswers.shift() ?? { ok: true as const, status: 200, value: this.writers },
    );
  };
  allTerms = (_slug: string, kind: 'category' | 'tag') =>
    Promise.resolve({
      ok: true as const,
      status: 200,
      value: kind === 'category' ? this.categories : this.tags,
    });
  createTerm = (_slug: string, kind: 'category' | 'tag', name: string) =>
    Promise.resolve({ ok: true as const, status: 201, value: term(`new-${name}`, kind, name) });

  private echo(content: PostContent, version: string): PostDetail {
    const named = (ids: readonly string[]) => ids.map((id) => ({ id, name: id, slug: id }));
    // The byline the save sent, named as the server would name it now (PP5.19): a new post with none is the caller's.
    const authorId = content.authorId ?? (this.saves.at(-1)?.kind === 'create' ? ACCOUNT : null);
    return postDetail({
      version,
      title: content.title,
      authorId,
      authorName: this.writers.find((writer) => writer.id === authorId)?.name ?? null,
      slug: content.slug ?? 'apple-pie',
      excerpt: content.excerpt,
      body: content.body,
      seoTitle: content.seoTitle,
      metaDescription: content.metaDescription,
      canonicalUrl: content.canonicalUrl,
      featuredImage: content.featuredImage,
      pinnableImage: content.pinnableImage,
      categories: named(content.categoryIds),
      tags: named(content.tagIds),
    });
  }
}

class FakeSites {
  constructor(private readonly site: SiteDetail = APPLE) {}

  get(slug: string) {
    return Promise.resolve(
      slug === this.site.slug
        ? { ok: true as const, status: 200, value: this.site }
        : {
            ok: false as const,
            problem: { status: 404, code: 'site-not-found', title: 'No site.' },
          },
    );
  }
  list() {
    return Promise.resolve({ ok: true, status: 200, value: { items: [], nextCursor: null } });
  }
}

let restore: (() => void)[] = [];

beforeEach(() => {
  localStorage.clear();
  vi.useFakeTimers({ shouldAdvanceTime: true });
  const dialog = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const range = Range.prototype as unknown as Record<string, unknown>;
  const had = {
    showModal: dialog['showModal'],
    close: dialog['close'],
    rects: range['getClientRects'],
    box: range['getBoundingClientRect'],
  };
  dialog['showModal'] = function (this: HTMLDialogElement) {
    this.setAttribute('open', '');
  };
  dialog['close'] = function (this: HTMLDialogElement) {
    if (this.hasAttribute('open')) {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    }
  };
  range['getClientRects'] = () => [] as unknown as DOMRectList;
  range['getBoundingClientRect'] = () => new DOMRect();
  restore = [
    () => {
      dialog['showModal'] = had.showModal;
      dialog['close'] = had.close;
      range['getClientRects'] = had.rects;
      range['getBoundingClientRect'] = had.box;
    },
  ];
});

afterEach(() => {
  restore.forEach((undo) => undo());
  vi.useRealTimers();
  localStorage.clear();
});

async function open(
  url: string,
  prepare: (posts: FakePosts) => void = () => undefined,
  site: SiteDetail = APPLE,
) {
  const posts = new FakePosts();
  prepare(posts);
  TestBed.configureTestingModule({
    providers: [
      { provide: PostsClient, useValue: posts },
      { provide: RecipesClient, useValue: { get: () => new Promise(() => undefined) } },
      { provide: SitesClient, useValue: new FakeSites(site) },
      { provide: SessionClient, useValue: { session: signal<SessionView | null>(VIEW) } },
      { provide: AccountClient, useValue: {} },
      { provide: DocumentLoad, useValue: { to: () => undefined } },
      {
        provide: BLOCK_EDITOR_LOADER,
        useValue: () =>
          Promise.resolve(
            (options: Parameters<typeof buildBlockEditor>[0]) => buildBlockEditor(options).handle,
          ),
      },
      provideRouter([
        { path: 'sign-in', component: SignInStandIn },
        { path: 'dashboard', children: dashboardRoutes },
      ]),
    ],
  });
  const harness = await RouterTestingHarness.create();
  const router = TestBed.inject(Router);
  const settle = async () => {
    for (let i = 0; i < 5; i += 1) {
      await harness.fixture.whenStable();
      harness.fixture.detectChanges();
      await vi.advanceTimersByTimeAsync(0);
    }
  };
  await router.navigateByUrl(url);
  await settle();
  const root = () => harness.routeNativeElement as HTMLElement;
  const main = () => root().querySelector('main') as HTMLElement;
  const input = (label: string) => {
    const match = [...main().querySelectorAll('pp-field')].find(
      (f) => f.querySelector('label')?.textContent?.replace('(optional)', '').trim() === label,
    );
    return match?.querySelector('input, textarea') as HTMLInputElement;
  };
  const type = async (control: HTMLInputElement, text: string) => {
    control.value = text;
    control.dispatchEvent(new Event('input'));
    await settle();
  };
  const select = (label: string) => {
    const match = [...main().querySelectorAll('pp-field')].find(
      (f) => f.querySelector('label')?.textContent?.replace('(optional)', '').trim() === label,
    );
    return (match?.querySelector('select') ?? null) as HTMLSelectElement | null;
  };
  const options = (label: string) =>
    [...(select(label)?.options ?? [])].map((option) => option.textContent?.trim());
  const pick = async (label: string, value: string) => {
    const control = select(label);
    if (control === null) {
      throw new Error(`No list named '${label}'.`);
    }
    control.value = value;
    control.dispatchEvent(new Event('change'));
    await settle();
  };
  const button = (name: string, within: ParentNode = root()) => {
    const match = [...within.querySelectorAll<HTMLElement>('button, a')].find(
      (b) => b.textContent?.trim() === name,
    );
    if (!match) {
      throw new Error(`No button named '${name}'.`);
    }
    return match;
  };
  const pause = async () => {
    await vi.advanceTimersByTimeAsync(SAVE_DELAY_MS);
    await settle();
  };
  // While a navigation waits on the guard, the router holds a pending task, so whenStable would wait for ever.
  const tick = async () => {
    for (let i = 0; i < 5; i += 1) {
      harness.fixture.detectChanges();
      await vi.advanceTimersByTimeAsync(0);
    }
  };
  return {
    posts,
    router,
    settle,
    tick,
    root,
    main,
    input,
    type,
    select,
    options,
    pick,
    button,
    pause,
    h1: () => main().querySelector('h1')?.textContent?.trim(),
    status: () => main().querySelector('pp-save-status')?.textContent?.replace(/\s+/g, ' ').trim(),
    notices: () =>
      [...main().querySelectorAll('pp-notice')].map((n) =>
        n.textContent?.replace(/\s+/g, ' ').trim(),
      ),
  };
}

const EDITOR_URL = `/dashboard/sites/apple-pie/posts/${POST_ID}`;

describe('the post editor (PP5.11)', () => {
  it('makes a new post once it has a title, then gives the screen its address', async () => {
    const page = await open('/dashboard/sites/apple-pie/posts/new');
    expect(page.h1()).toBe('New post');
    expect(page.input('Title')).toBeDefined();

    await page.type(page.input('Excerpt'), 'A pie for fall.');
    await page.pause();
    expect(page.posts.saves).toEqual([]);

    await page.type(page.input('Title'), 'Apple pie');
    await page.pause();

    expect(page.posts.saves).toEqual([
      {
        kind: 'create',
        key: expect.stringMatching(/^post-save-/),
        content: expect.objectContaining({
          title: 'Apple pie',
          slug: null,
          excerpt: 'A pie for fall.',
        }),
      },
    ]);
    expect(page.router.url).toBe(EDITOR_URL);
    expect(page.input('Address').value).toBe('apple-pie');
    expect(page.main().textContent).toContain(
      'Once it is published, readers find it at apple-pie.pantrypress.app/apple-pie/',
    );
  });

  it('shows a saved post and saves an edit with its version, sending the byline back', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({
          excerpt: 'Flaky.',
          categories: [{ id: 'c2', name: 'Fall', slug: 'fall' }],
        }),
      };
    });
    expect(page.h1()).toBe('Apple pie');
    expect(page.input('Excerpt').value).toBe('Flaky.');
    expect(page.select('Writer')?.value).toBe(ACCOUNT);

    await page.type(page.input('Search title'), 'The best apple pie');
    await page.pause();

    expect(page.posts.saves).toEqual([
      expect.objectContaining({
        kind: 'update',
        version: 'AAAAAAAAB9A=',
        content: expect.objectContaining({
          seoTitle: 'The best apple pie',
          authorId: ACCOUNT,
          categoryIds: ['c2'],
        }),
      }),
    ]);
    expect(page.status()).toContain('Saved');
    expect(page.main().textContent).toContain('18 characters. Search results show about 60.');
  });

  // PP6.1b: the images have no box yet, so an edit of anything else sends them back as read.
  it('keeps the featured and pinnable images through an edit of something else', async () => {
    const featuredImage = { mediaId: 'm1', alt: 'A slice' };
    const pinnableImage = { mediaId: 'm2', alt: 'Pin it' };
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ featuredImage, pinnableImage }),
      };
    });

    await page.type(page.input('Search title'), 'The best apple pie');
    await page.pause();

    expect(page.posts.saves).toEqual([
      expect.objectContaining({
        kind: 'update',
        content: expect.objectContaining({
          seoTitle: 'The best apple pie',
          featuredImage,
          pinnableImage,
        }),
      }),
    ]);
  });

  it('adds a tag by name for an editor, and files the post under it', async () => {
    const page = await open(EDITOR_URL);
    expect(page.main().textContent).toContain('This blog has no tags yet.');

    await page.type(page.input('New tag'), 'Fall baking');
    page.button('Add tag').click();
    await page.settle();
    await page.pause();

    expect(page.posts.saves.at(-1)?.content.tagIds).toEqual(['new-Fall baking']);
  });

  it('chooses a word the blog already has rather than making it again', async () => {
    const page = await open(EDITOR_URL);
    await page.type(page.input('New category'), ' fall ');
    page.button('Add category').click();
    await page.settle();
    await page.pause();

    expect(page.posts.saves.at(-1)?.content.categoryIds).toEqual(['c2']);
  });

  it('keeps a summary to one line: a line break becomes a space in the box', async () => {
    const page = await open(EDITOR_URL);
    await page.type(page.input('Excerpt'), 'Flaky crust.\nTart apples.');
    await page.pause();

    expect(page.input('Excerpt').value).toBe('Flaky crust. Tart apples.');
    expect(page.posts.saves.at(-1)?.content.excerpt).toBe('Flaky crust. Tart apples.');
  });

  it('asks at once, and promises nothing it cannot keep, when a new post has no title', async () => {
    const page = await open('/dashboard/sites/apple-pie/posts/new');
    await page.type(page.input('Excerpt'), 'A start.');
    const leaving = page.router.navigateByUrl('/dashboard/sites/apple-pie/posts');
    await page.tick();

    const question = page.root().querySelector<HTMLDialogElement>('dialog[open]');
    expect(question?.textContent).toContain('saved once the post has a title');
    page.button('Leave anyway', question!).click();
    expect(await leaving).toBe(true);
  });

  it("says when there is no such post, or when it couldn't be read", async () => {
    const gone = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: false,
        problem: { status: 404, code: 'post-not-found', title: 'No.' },
      };
    });
    expect(gone.main().textContent).toContain("We couldn't find that post");
    TestBed.resetTestingModule();

    const failed = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = { ok: false, problem: { status: 0, code: 'unreachable', title: 'No.' } };
    });
    expect(failed.notices()[0]).toContain("The post couldn't be loaded");
  });

  it('stops for a post changed elsewhere, and keeps my edits over it on request', async () => {
    const page = await open(EDITOR_URL, (posts) =>
      posts.answers.push({
        ok: false,
        problem: { status: 409, code: 'post-changed', title: 'Changed.' },
      }),
    );
    await page.type(page.input('Excerpt'), 'Mine');
    await page.pause();
    expect(page.notices()[0]).toContain('This post was changed somewhere else');

    page.posts.getAnswer = {
      ok: true,
      status: 200,
      value: postDetail({ version: 'v9', title: 'Their title' }),
    };
    page.button('Keep my changes').click();
    await page.settle();
    await page.pause();

    expect(page.posts.saves.at(-1)).toEqual(
      expect.objectContaining({
        version: 'v9',
        content: expect.objectContaining({ title: 'Their title', excerpt: 'Mine' }),
      }),
    );
    expect(page.input('Title').value).toBe('Their title');
  });

  it('holds a post in the trash read-only until it is put back', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ deletedAt: '2026-11-27T09:00:00Z' }),
      };
    });
    expect(page.notices()[0]).toContain('This post is in the trash');
    expect(page.input('Title').readOnly).toBe(true);

    page.button('Put it back').click();
    await page.settle();
    expect(page.posts.restored).toBe(1);
    expect(page.input('Title').readOnly).toBe(false);
  });

  // PP5.22: deleting from the editor, which asks first and then leaves the post on screen read-only.
  it('asks before deleting, and does nothing when the question is cancelled', async () => {
    const page = await open(EDITOR_URL);
    page.button('Delete').click();
    await page.settle();

    const question = page.root().querySelector('dialog[open]');
    expect(question?.textContent).toContain('Move this post to the trash?');
    page.button('Cancel', question as ParentNode).click();
    await page.settle();

    expect(page.posts.deletes).toEqual([]);
    expect(page.input('Title').readOnly).toBe(false);
  });

  it('moves the post to the trash, says so with Undo, and holds it read-only', async () => {
    const page = await open(EDITOR_URL);
    page.button('Delete').click();
    await page.settle();
    page.button('Move to trash', page.root().querySelector('dialog[open]') as ParentNode).click();
    await page.settle();

    expect(page.posts.deletes[0]?.id).toBe(POST_ID);
    expect(page.posts.deletes[0]?.key).toMatch(/^post-delete-/);
    expect(page.notices()[0]).toContain('This post is in the trash');
    expect(page.input('Title').readOnly).toBe(true);
    // The header's Delete has gone with the post, so focus is on the one way back.
    expect(document.activeElement?.textContent?.trim()).toBe('Put it back');

    const toast = TestBed.inject(PpToaster).toasts().at(-1)!;
    expect(toast.message).toBe('“Apple pie” is in the trash.');
    expect(toast.action?.label).toBe('Undo');
  });

  it('tells a post readers can see to be taken down first, and deletes nothing', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = { ok: true, status: 200, value: postDetail({ status: 'published' }) };
    });
    page.button('Delete').click();
    await page.settle();

    const question = page.root().querySelector('dialog[open]');
    expect(question?.textContent).toContain('Take this post down first');
    expect(question?.textContent).toContain('Readers can see this post.');
    page.button('See what to do', question as ParentNode).click();
    await page.settle();

    // The question hands over to the panel that takes a post down (PP5.14), and nothing was deleted.
    expect(page.posts.deletes).toEqual([]);
    expect(page.root().querySelector('ppa-post-publish-panel')).not.toBeNull();
  });

  // PP5.21: its own address went while it was in the trash, so the notice says why and offers the one way back.
  it('puts a post back at a new address when its own has gone, and says where it landed', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ deletedAt: '2026-11-27T09:00:00Z' }),
      };
      posts.putBackAnswers.push({
        ok: false,
        problem: { status: 409, code: 'post-slug-taken', title: 'Another post has it.' },
      });
      posts.putBackTo = postDetail({ deletedAt: null, slug: 'apple-pie-2' });
    });

    page.button('Put it back').click();
    await page.settle();
    expect(page.notices()[0]).toContain("This post's web address isn't free any more");
    // One notice says why and offers the way on, so the refusal is not said twice.
    expect(page.notices().filter((said) => said?.includes('isn’t free') === true)).toHaveLength(0);

    page.button('Put it back at a new address').click();
    await page.settle();

    expect(page.posts.putBacks).toEqual([undefined, { derive: true }]);
    expect(page.input('Title').readOnly).toBe(false);
    expect(TestBed.inject(PpToaster).toasts().at(-1)?.message).toBe(
      'This post is back, at /apple-pie-2/.',
    );
  });

  it('asks before leaving with a change not saved, and stays unless told to go', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      for (let i = 0; i < 20; i++) {
        posts.answers.push({
          ok: false,
          problem: { status: 0, code: 'unreachable', title: 'Offline.' },
        });
      }
    });
    await page.type(page.input('Excerpt'), 'Not saved');
    const leaving = page.router.navigateByUrl('/dashboard/sites/apple-pie/posts');
    await vi.advanceTimersByTimeAsync(4000);
    await page.tick();
    const question = page.root().querySelector<HTMLDialogElement>('dialog[open]');
    expect(question?.textContent).toContain("Your latest changes aren't saved yet");
    page.button('Stay on this page', question!).click();
    await page.tick();
    expect(await leaving).toBe(false);
    expect(page.router.url).toBe(EDITOR_URL);

    const again = page.router.navigateByUrl('/dashboard/sites/apple-pie/posts');
    await vi.advanceTimersByTimeAsync(4000);
    await page.tick();
    page.button('Leave anyway', page.root().querySelector('dialog[open]')!).click();
    expect(await again).toBe(true);
    expect(localStorage.getItem(`pp-post-draft:${ACCOUNT}:apple-pie:${POST_ID}`)).toContain(
      'Not saved',
    );
  });

  it('leaves at once when everything is saved', async () => {
    const page = await open(EDITOR_URL);
    expect(await page.router.navigateByUrl('/dashboard/sites/apple-pie/posts')).toBe(true);
  });

  it('passes axe with the post and its settings showing (contrast is the browser run’s)', async () => {
    const page = await open(EDITOR_URL);
    const results = await axe.run(page.main(), {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
      rules: { 'color-contrast': { enabled: false } },
    });

    expect(
      results.violations.map(
        (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
      ),
    ).toEqual([]);
  });
});

describe('who a post is by, in the editor (PP5.20, POST-004)', () => {
  const words = (element: Element) => element.textContent?.replace(/\s+/g, ' ').trim() ?? '';

  it("offers an Editor the blog's people, the caller first, and no way back to nobody", async () => {
    const page = await open(EDITOR_URL);

    expect(page.options('Writer')).toEqual([
      'Robin Baker (you)',
      'Sam Crumb',
      'Someone with no name yet',
    ]);
    expect(page.select('Writer')?.value).toBe(ACCOUNT);
    expect(page.main().textContent).toContain("Each name is that writer's own.");
    // One read of the list, however often the screen renders.
    expect(page.posts.writerReads).toBe(1);
  });

  it('offers no one yet for a post with no writer, and saves the one chosen', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ authorId: null, authorName: null }),
      };
    });
    expect(page.options('Writer')?.[0]).toBe('No one yet');
    expect(page.select('Writer')?.value).toBe('');

    await page.pick('Writer', SAM);
    await page.pause();

    expect(page.posts.saves).toEqual([
      expect.objectContaining({
        kind: 'update',
        content: expect.objectContaining({ authorId: SAM }),
      }),
    ]);
    // The answer's own byline is what the box shows: the server decides, and "No one yet" is gone.
    expect(page.select('Writer')?.value).toBe(SAM);
    expect(page.options('Writer')).not.toContain('No one yet');
    expect(page.status()).toContain('Saved');
  });

  it('keeps a writer the blog no longer offers, and says what that means', async () => {
    const gone = 'c0ffee00-0000-4000-8000-000000000000';
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ authorId: gone, authorName: 'Dana Fields' }),
      };
    });

    expect(page.options('Writer')?.at(-1)).toBe('Dana Fields');
    expect(page.select('Writer')?.value).toBe(gone);
    // Said in the box's own hint, so it is read out with the box - which is where "Show me" drops focus.
    const box = page.select('Writer')!;
    const described = (box.getAttribute('aria-describedby') ?? '')
      .split(' ')
      .map((id) => page.main().querySelector(`#${id}`)?.textContent ?? '')
      .join(' ');
    expect(described).toContain("doesn't write here now");
    expect(described).toContain("An author can only open a post they're named on.");
    // Nothing is saved by showing it: the byline moves only when somebody chooses.
    await page.pause();
    expect(page.posts.saves).toEqual([]);

    // An edit sends their id back, which is what keeps the post theirs (the server asks about membership only
    // when a byline moves).
    await page.type(page.input('Excerpt'), 'Flaky.');
    await page.pause();
    expect(page.posts.saves.at(-1)?.content.authorId).toBe(gone);
  });

  it("says when the blog's people could not be read, offers the caller all the same, and tries again", async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ authorId: SAM, authorName: 'Sam Crumb' }),
      };
      posts.writerAnswers.push({
        ok: false,
        problem: { status: 503, code: 'unavailable', title: 'Not now.' },
      });
    });

    expect(page.notices().join(' ')).toContain("The people who write here couldn't be loaded");
    // Without the list there is still a way to take the post on, and the writer it has is never dropped.
    expect(page.options('Writer')).toEqual(['You', 'Sam Crumb']);
    // A list that could not be read knows nothing about who writes here, so it says nothing about this writer.
    expect(page.main().textContent).not.toContain("doesn't write here now");

    page.button('Try again').click();
    await page.settle();

    expect(page.posts.writerReads).toBe(2);
    expect(page.options('Writer')).toEqual([
      'Robin Baker (you)',
      'Sam Crumb',
      'Someone with no name yet',
    ]);
    expect(page.notices().join(' ')).not.toContain("couldn't be loaded");
  });

  it('shows an Author the byline as a sentence, and asks nobody who may write here', async () => {
    const page = await open(
      EDITOR_URL,
      (posts) => {
        posts.getAnswer = {
          ok: true,
          status: 200,
          value: postDetail({ authorId: SAM, authorName: 'Sam Crumb' }),
        };
      },
      { ...APPLE, role: 'author' },
    );

    expect(page.select('Writer')).toBeNull();
    expect(page.main().textContent).toContain('Written by Sam Crumb.');
    expect(page.main().textContent).toContain(
      "An editor or this blog's owner chooses who a post is by.",
    );
    // An Author is offered only themself (PP5.19), so the list is worth nothing to this screen.
    expect(page.posts.writerReads).toBe(0);

    // Their save sends the byline it read, so nothing of theirs moves it.
    await page.type(page.input('Excerpt'), 'Flaky.');
    await page.pause();
    expect(page.posts.saves.at(-1)?.content.authorId).toBe(SAM);
  });

  it('offers no choice before a post exists, then the writer the save settled on', async () => {
    const page = await open('/dashboard/sites/apple-pie/posts/new');

    expect(page.select('Writer')).toBeNull();
    expect(page.main().textContent).toContain('Written by you.');
    expect(page.main().textContent).toContain("You can give it to someone else once it's saved.");

    await page.type(page.input('Title'), 'Apple pie');
    await page.pause();

    // A new post sends no byline (PP5.6: it is the person who made it), and the picker opens on them.
    expect(page.posts.saves).toEqual([
      expect.objectContaining({
        kind: 'create',
        content: expect.objectContaining({ authorId: null }),
      }),
    ]);
    expect(page.select('Writer')?.value).toBe(ACCOUNT);

    // The byline the server settled is sent back by the next save, never cleared by it.
    await page.type(page.input('Excerpt'), 'Flaky.');
    await page.pause();
    expect(page.posts.saves.at(-1)).toEqual(
      expect.objectContaining({
        kind: 'update',
        content: expect.objectContaining({ authorId: ACCOUNT }),
      }),
    );
  });

  it('shows a refused byline beside the picker', async () => {
    const page = await open(EDITOR_URL, (posts) =>
      posts.answers.push({
        ok: false,
        problem: {
          status: 400,
          code: 'validation-failed',
          title: 'Check what you typed.',
          errors: { 'content.authorId': ['They no longer write here.'] },
        },
      }),
    );

    await page.pick('Writer', SAM);
    await page.pause();

    const field = [...page.main().querySelectorAll('pp-field')].find((f) =>
      f.querySelector('select'),
    );
    expect(words(field!)).toContain('They no longer write here.');
  });

  it('cannot be chosen while the post is in the trash', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ deletedAt: '2026-11-27T10:00:00Z' }),
      };
    });

    expect(page.select('Writer')?.disabled).toBe(true);
  });

  it('sends the person to sign in when the writers answer that the session ended', async () => {
    const page = await open(EDITOR_URL, (posts) =>
      posts.writerAnswers.push({
        ok: false,
        problem: { status: 401, code: 'session-ended', title: 'Sign in again.' },
      }),
    );

    expect(page.router.url).toBe(
      `/sign-in?next=${encodeURIComponent(EDITOR_URL)}&reason=signed-out`,
    );
  });

  it('passes axe with the delete question and the trash notice showing (PP5.22)', async () => {
    const page = await open(EDITOR_URL);
    page.button('Delete').click();
    await page.settle();

    const tags = {
      type: 'tag' as const,
      values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'],
    };
    const asked = await axe.run(page.root(), {
      runOnly: tags,
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(asked.violations.map((v) => v.id)).toEqual([]);

    page.button('Move to trash', page.root().querySelector('dialog[open]') as ParentNode).click();
    await page.settle();
    const trashed = await axe.run(page.root(), {
      runOnly: tags,
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(trashed.violations.map((v) => v.id)).toEqual([]);
  });

  it('passes axe with the picker showing (contrast is the browser run’s)', async () => {
    const page = await open(EDITOR_URL);
    const results = await axe.run(page.main(), {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
      rules: { 'color-contrast': { enabled: false } },
    });

    expect(results.violations.map((v) => v.id)).toEqual([]);
  });
});

describe('history in the post editor (PP5.12, POST-003)', () => {
  const dialogNamed = (page: Awaited<ReturnType<typeof open>>, heading: string) =>
    [...page.root().querySelectorAll<HTMLElement>('pp-dialog, pp-drawer')].find((modal) =>
      modal.textContent?.includes(heading),
    ) as HTMLElement;

  it('offers History once the post has been saved, never for a new one', async () => {
    const made = await open('/dashboard/sites/apple-pie/posts/new');
    expect(() => made.button('History')).toThrow();
    TestBed.resetTestingModule();

    const saved = await open(EDITOR_URL);
    expect(saved.button('History')).toBeDefined();
  });

  it('puts a chosen version back after asking, and the boxes carry on from it, with an undo', async () => {
    const page = await open(EDITOR_URL);
    page.button('History').click();
    await page.settle();
    const drawer = page.root().querySelector('pp-drawer') as HTMLElement;
    expect(drawer.textContent).toContain('Version 4');

    (drawer.querySelector('[data-version="r3"]') as HTMLElement).click();
    await page.settle();
    expect(drawer.textContent).toContain('Apple tart');
    page.button('Use this version', drawer).click();
    await page.settle();

    const question = dialogNamed(page, 'Use this version?');
    expect(question.textContent).toContain('Your post goes back to the words of version 3');
    expect(question.textContent).toContain('What it says now is kept as a version');
    expect(page.posts.versionRestores).toEqual([]);

    page.button('Use this version', question).click();
    await page.settle();

    expect(page.posts.versionRestores).toEqual([
      { revision: 'r3', version: 'AAAAAAAAB9A=', key: expect.stringMatching(/^post-restore-/) },
    ]);
    expect(page.input('Title').value).toBe('Apple tart');
    expect(page.root().querySelector('pp-drawer dialog')?.hasAttribute('open')).toBe(false);
    const toaster = TestBed.inject(PpToaster);
    const toast = toaster.toasts().at(-1)!;
    expect(toast.message).toBe('Version 3 is back.');

    // The next edit is saved at the version the restore answered with.
    await page.type(page.input('Excerpt'), 'Tart now.');
    await page.pause();
    expect(page.posts.saves.at(-1)).toEqual(
      expect.objectContaining({ kind: 'update', version: 'AAAAAAAAB9A=r' }),
    );

    // Undo puts back the version the restore kept.
    toast.action!.run();
    await page.settle();
    expect(page.posts.versionRestores.at(-1)?.revision).toBe('r5');
    expect(toaster.toasts().at(-1)?.message).toBe('Your post is back as it was.');
  });

  it('says why nothing was put back, and tries again with the same key', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.restoreAnswers.push({
        ok: false,
        problem: { status: 0, code: 'unreachable', title: 'No connection.' },
      });
    });
    page.button('History').click();
    await page.settle();
    const drawer = page.root().querySelector('pp-drawer') as HTMLElement;
    (drawer.querySelector('[data-version="r3"]') as HTMLElement).click();
    await page.settle();
    page.button('Use this version', drawer).click();
    await page.settle();
    const question = dialogNamed(page, 'Use this version?');

    page.button('Use this version', question).click();
    await page.settle();
    expect(question.textContent).toContain("We couldn't reach PantryPress");

    page.button('Try again', question).click();
    await page.settle();

    const [first, second] = page.posts.versionRestores;
    expect(second.key).toBe(first.key);
    expect(page.input('Title').value).toBe('Apple tart');
  });

  it('keeps a post in the trash as it is, and says why', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ deletedAt: '2026-11-26T13:00:00Z' }),
      };
    });
    page.button('History').click();
    await page.settle();
    const drawer = page.root().querySelector('pp-drawer') as HTMLElement;
    (drawer.querySelector('[data-version="r3"]') as HTMLElement).click();
    await page.settle();

    expect(drawer.textContent).toContain('Put the post back from the trash first');
    expect((page.button('Use this version', drawer) as HTMLButtonElement).disabled).toBe(true);
  });
});

describe('history in the post editor, when things go wrong (PP5.12)', () => {
  const question = (page: Awaited<ReturnType<typeof open>>) =>
    [...page.root().querySelectorAll<HTMLElement>('pp-dialog')].find((modal) =>
      modal.textContent?.includes('Use this version?'),
    ) as HTMLElement;

  async function openVersion(page: Awaited<ReturnType<typeof open>>) {
    page.button('History').click();
    await page.settle();
    const drawer = page.root().querySelector('pp-drawer') as HTMLElement;
    (drawer.querySelector('[data-version="r3"]') as HTMLElement).click();
    await page.settle();
    return drawer;
  }

  it('says plainly when a version names a recipe the blog no longer has, and offers Close', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.restoreAnswers.push({
        ok: false,
        problem: {
          status: 400,
          code: 'validation-failed',
          title: 'Some of the details need another look.',
          errors: {
            'body.doc.content[1].attrs.recipeId': [
              "This recipe card points at a recipe that isn't on this blog.",
            ],
          },
        },
      });
    });
    const drawer = await openVersion(page);
    page.button('Use this version', drawer).click();
    await page.settle();

    page.button('Use this version', question(page)).click();
    await page.settle();

    expect(question(page).textContent).toContain("a recipe that isn't on this blog any more");
    page.button('Close', question(page)).click();
    await page.settle();
    expect(page.posts.versionRestores).toHaveLength(1);
    expect(page.input('Title').value).toBe('Apple pie');
  });

  it.each(['body.doc.content[1].attrs.mediaId', 'body.doc.content[1].attrs.images[0].mediaId'])(
    'says plainly when a version has a photo the blog cannot use (PP6.1a): %s',
    async (field) => {
      const page = await open(EDITOR_URL, (posts) => {
        posts.restoreAnswers.push({
          ok: false,
          problem: {
            status: 400,
            code: 'validation-failed',
            title: 'Some of the details need another look.',
            errors: {
              [field]: ["This photo isn't one this blog can use. Choose another, or take it out."],
            },
          },
        });
      });
      const drawer = await openVersion(page);
      page.button('Use this version', drawer).click();
      await page.settle();

      page.button('Use this version', question(page)).click();
      await page.settle();

      expect(question(page).textContent).toContain("a photo this blog can't use");
    },
  );

  it('takes the Undo away once the post is written on again', async () => {
    const page = await open(EDITOR_URL);
    const drawer = await openVersion(page);
    page.button('Use this version', drawer).click();
    await page.settle();
    page.button('Use this version', question(page)).click();
    await page.settle();
    const toaster = TestBed.inject(PpToaster);
    expect(toaster.toasts().some((toast) => toast.action?.label === 'Undo')).toBe(true);

    await page.type(page.input('Excerpt'), 'Written after.');

    expect(toaster.toasts().some((toast) => toast.action?.label === 'Undo')).toBe(false);
  });

  it('says what to fix before a version can be used while an edit cannot be saved', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.answers.push({
        ok: false,
        problem: {
          status: 400,
          code: 'validation-failed',
          title: 'No.',
          errors: { 'content.excerpt': ['Keep it shorter.'] },
        },
      });
    });
    await page.type(page.input('Excerpt'), 'Far too long.');
    await page.pause();
    const drawer = await openVersion(page);

    expect(drawer.textContent).toContain("Fix what's marked on the page first");
    expect((page.button('Use this version', drawer) as HTMLButtonElement).disabled).toBe(true);
  });
});

describe('the posts list (PP5.11)', () => {
  it('lists the posts with links to their editor and a New post action', async () => {
    const page = await open('/dashboard/sites/apple-pie/posts', (posts) => {
      posts.listAnswer = {
        ok: true,
        status: 200,
        value: {
          items: [{ ...postDetail(), status: 'published' }],
          nextCursor: null,
        },
      };
    });

    expect(page.h1()).toBe('Posts');
    const link = page.button('Apple pie') as HTMLAnchorElement;
    expect(link.getAttribute('href')).toBe(EDITOR_URL);
    expect(page.main().textContent).toContain('Published');
    expect(page.button('New post').getAttribute('href')).toBe(
      '/dashboard/sites/apple-pie/posts/new',
    );
  });

  it('says when there are none, and when they could not be read', async () => {
    const empty = await open('/dashboard/sites/apple-pie/posts');
    expect(empty.main().textContent).toContain('Nothing here yet');
    TestBed.resetTestingModule();

    const failed = await open('/dashboard/sites/apple-pie/posts', (posts) => {
      posts.listAnswer = {
        ok: false,
        problem: { status: 500, code: 'unexpected-error', title: 'No.' },
      };
    });
    expect(failed.main().textContent).toContain("Your posts couldn't be loaded");
  });
});

describe('publishing from the editor (PP5.18; POST-005, POST-006, POST-010, BIZ-001)', () => {
  type Page = Awaited<ReturnType<typeof open>>;
  const drawer = (page: Page) =>
    [...page.root().querySelectorAll<HTMLElement>('pp-drawer')].find(
      (d) => d.querySelector('#publish-standing-heading, h2')?.textContent?.trim() !== 'History',
    ) as HTMLElement;
  const dialogNamed = (page: Page, heading: string) =>
    [...page.root().querySelectorAll<HTMLElement>('pp-dialog')].find(
      (d) => d.querySelector('h2')?.textContent?.trim() === heading,
    ) as HTMLElement;
  const words = (element: Element) => element.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  const toasts = () =>
    TestBed.inject(PpToaster)
      .toasts()
      .map((t) => t.message);
  const openPanel = async (page: Page) => {
    (
      page.root().querySelector('pp-page-header button[data-variant="primary"]') as HTMLElement
    ).click();
    await page.settle();
    // Saving settles on its own clock: a waiting save is sent, and its answer looked for every 50 ms.
    await vi.advanceTimersByTimeAsync(200);
    await page.settle();
    return drawer(page);
  };
  const choose = async (page: Page, panel: HTMLElement, label: string) => {
    const radio = [...panel.querySelectorAll('label')]
      .find((l) => l.textContent?.trim() === label)
      ?.querySelector('input') as HTMLInputElement;
    radio.click();
    await page.settle();
  };
  const boxIn = (within: HTMLElement, label: string) =>
    [...within.querySelectorAll('pp-field')]
      .find(
        (f) => f.querySelector('label')?.textContent?.replace('(optional)', '').trim() === label,
      )
      ?.querySelector('input, textarea') as HTMLInputElement;
  /** What the post's history answers: readers were last shown it at `from`, and its address is now `to`. */
  const publishedAt = (posts: FakePosts, from: string, to: string) => {
    posts.history = () =>
      Promise.resolve({
        ok: true as const,
        status: 200,
        value: {
          items: [
            { id: 'r9', number: 9, kind: 'draft' as const, at: '2026-11-29T12:00:00Z' },
            { id: 'r8', number: 8, kind: 'published' as const, at: '2026-11-01T12:00:00Z' },
          ],
          nextCursor: null,
        },
      });
    posts.compare = () =>
      Promise.resolve({
        ok: true,
        status: 200,
        value: {
          from: { revision: 'r8', number: 8, at: '2026-11-01T12:00:00Z' },
          to: { revision: null, number: null, at: '2026-11-29T12:00:00Z' },
          fields: [{ field: 'slug', from, to, changed: from !== to }],
          blocks: [],
        },
      });
  };
  const ofKind = (page: Page, ...kinds: string[]) =>
    page.posts.log.filter((entry) => kinds.includes(entry.kind));

  it('offers Publish once the post has been saved, never for a new one', async () => {
    const made = await open('/dashboard/sites/apple-pie/posts/new');
    expect(() => made.button('Publish')).toThrow();
    TestBed.resetTestingModule();

    const saved = await open(EDITOR_URL);
    expect(saved.button('Publish')).toBeDefined();
    expect(words(saved.root().querySelector('pp-page-header')!)).toContain('Draft');
  });

  it('saves what was typed, checks the post, and publishes it in one confirmed action', async () => {
    const page = await open(EDITOR_URL);
    await page.type(page.input('Excerpt'), 'A deep pie.');

    const panel = await openPanel(page);
    expect(words(panel)).toContain('This post is a draft. Nobody sees it yet.');
    expect(words(panel)).toContain('Nothing to fix. Your post is ready.');
    // The check is of what is on the screen: the save goes first.
    expect(page.posts.log.map((entry) => entry.kind)).toEqual(['update', 'readiness']);

    page.button('Publish now', panel).click();
    await page.settle();

    const [publish] = ofKind(page, 'publish');
    expect(publish).toEqual({
      kind: 'publish',
      version: 'AAAAAAAAB9A=+',
      key: expect.stringMatching(/^post-publish-/),
    });
    expect(toasts().at(-1)).toBe('Published. Your post is on its way to your blog.');
    expect(panel.querySelector('dialog')?.hasAttribute('open')).toBe(false);
    expect(words(page.root().querySelector('pp-page-header')!)).toContain('Publishing…');

    // Saving carries on from the version the publish answered with.
    await page.type(page.input('Excerpt'), 'A deeper pie.');
    await page.pause();
    expect(page.posts.saves.at(-1)).toEqual(
      expect.objectContaining({ kind: 'update', version: 'AAAAAAAAB9A=+p' }),
    );
  });

  it('holds publishing back while something must be fixed, and takes the person to it', async () => {
    const page = await open(EDITOR_URL, (posts) =>
      posts.readinessAnswers.push({
        ok: true,
        status: 200,
        value: {
          ...READY,
          ready: false,
          items: [
            readinessItem({
              code: 'placeholder-left',
              severity: 'blocking',
              message: 'Replace [[name]].',
            }),
            readinessItem({
              code: 'image-alt-missing',
              path: 'body.doc.content[0].attrs.alt',
              message: 'Describe the photo.',
            }),
            readinessItem({
              code: 'email-not-verified',
              severity: 'blocking',
              path: null,
              message: 'Confirm your email.',
            }),
          ],
        },
      }),
    );
    const panel = await openPanel(page);

    const items = [...panel.querySelectorAll('.item')].map(words);
    expect(items[0]).toContain('Must fix');
    expect(items[0]).toContain('Replace [[name]].');
    expect(items[1]).toContain('Worth a look');
    // What is not in the post has nowhere to go.
    expect(items[2]).not.toContain('Show me');
    expect(items[2]).toContain('Send the email again');
    expect(items[0]).toContain('Search description');
    expect(items[1]).toContain('Part 1 of the post');
    const publish = page.button('Publish now', panel) as HTMLButtonElement;
    expect(publish.disabled).toBe(true);
    expect(publish.getAttribute('aria-describedby')).toBe('publish-blocked-note');

    (panel.querySelector('.item button') as HTMLButtonElement).click();
    await page.settle();
    await vi.advanceTimersByTimeAsync(1);
    await page.settle();
    expect(panel.querySelector('dialog')?.hasAttribute('open')).toBe(false);
    expect(document.activeElement?.getAttribute('data-field')).toBe('metaDescription');
    expect(ofKind(page, 'publish')).toEqual([]);
  });

  it('takes an Editor from "choose who this post is by" to the box that does it (PP5.20)', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ authorId: null, authorName: null }),
      };
      posts.readinessAnswers.push({
        ok: true,
        status: 200,
        value: {
          ...READY,
          items: [
            readinessItem({
              code: 'author-missing',
              path: 'authorId',
              message: 'Choose who this post is by, so readers and search results can see it.',
            }),
          ],
        },
      });
    });
    const panel = await openPanel(page);

    const item = panel.querySelector('.item') as HTMLElement;
    expect(words(item)).toContain("Who it's by");
    expect(words(item)).toContain('Choose who this post is by');
    // It is theirs to put right, so nothing says otherwise.
    expect(words(item)).not.toContain('An editor');

    (item.querySelector('button') as HTMLButtonElement).click();
    await page.settle();
    await vi.advanceTimersByTimeAsync(1);
    await page.settle();

    expect(panel.querySelector('dialog')?.hasAttribute('open')).toBe(false);
    expect(document.activeElement?.getAttribute('data-field')).toBe('authorId');
  });

  it('tells an Author who chooses the byline, and offers them no way to it (PP5.20)', async () => {
    const page = await open(
      EDITOR_URL,
      (posts) => {
        posts.getAnswer = {
          ok: true,
          status: 200,
          value: postDetail({ authorId: null, authorName: null }),
        };
        posts.readinessAnswers.push({
          ok: true,
          status: 200,
          value: {
            ...READY,
            items: [
              readinessItem({
                code: 'author-missing',
                path: 'authorId',
                message: 'Choose who this post is by, so readers and search results can see it.',
              }),
            ],
          },
        });
      },
      { ...APPLE, role: 'author' },
    );
    const panel = await openPanel(page);

    const item = panel.querySelector('.item') as HTMLElement;
    // Shown, never hidden - it is why the post's search result is thin - but it says whose it is to put right.
    expect(words(item)).toContain('Choose who this post is by');
    expect(words(item)).toContain("An editor or this blog's owner chooses who a post is by.");
    expect(words(item)).not.toContain('Show me');
    // A warning never holds publishing back.
    expect((page.button('Publish now', panel) as HTMLButtonElement).disabled).toBe(false);
  });

  it('reads the check again after a refusal, and asks again under a new key; a lost answer keeps its key', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.actionAnswers.push(
        { ok: false, problem: { status: 0, code: 'unreachable', title: 'No.' } },
        { ok: false, problem: { status: 409, code: 'post-not-ready', title: 'Not ready.' } },
      );
    });
    const panel = await openPanel(page);

    page.button('Publish now', panel).click();
    await page.settle();
    expect(words(panel)).toContain("we don't know yet whether that worked");
    page.button('Publish now', panel).click();
    await page.settle();
    expect(words(panel)).toContain('Something stops this post being published.');
    expect(ofKind(page, 'readiness')).toHaveLength(2);
    page.button('Publish now', panel).click();
    await page.settle();

    const keys = ofKind(page, 'publish').map((entry) => entry.key);
    expect(keys[0]).toBe(keys[1]);
    expect(keys[2]).not.toBe(keys[1]);
  });

  it("sets a time in the site's zone, and says when a clock change moved it", async () => {
    const page = await open(EDITOR_URL);
    const panel = await openPanel(page);
    expect([...page.posts.slugs]).toEqual(['apple-pie']);
    await choose(page, panel, 'Later');
    expect(words(panel)).toContain('Time (Chicago time)');
    await page.type(boxIn(panel, 'Day'), '2027-03-14');
    await page.type(boxIn(panel, 'Time (Chicago time)'), '02:30');

    page.button('Schedule', panel).click();
    await page.settle();

    expect(ofKind(page, 'schedule')).toEqual([
      {
        kind: 'schedule',
        version: 'AAAAAAAAB9A=',
        key: expect.stringMatching(/^post-schedule-/),
        body: { date: '2027-03-14', time: '02:30' },
      },
    ]);
    expect(toasts().at(-1)).toMatch(
      /^Set to publish Sunday, March 14, 2027 at 3:30.AM, Chicago time\./,
    );
    expect(toasts().at(-1)).toMatch(
      /The clocks change that night, so 2:30.AM doesn't happen; it's set for 3:30.AM\./,
    );
    expect(words(page.root().querySelector('pp-page-header')!)).toContain('Scheduled');
  });

  it('cancels a time, and offers no time at all for a live post, only its changes and taking it down', async () => {
    const scheduled = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ status: 'scheduled', scheduledAt: '2099-03-14T08:30:00Z' }),
      };
    });
    let panel = await openPanel(scheduled);
    expect(words(panel)).toContain('This post is set to publish');
    scheduled.button('Cancel the time', panel).click();
    await scheduled.settle();
    await vi.advanceTimersByTimeAsync(1);
    await scheduled.settle();
    expect(ofKind(scheduled, 'unschedule')).toHaveLength(1);
    expect(words(panel)).toContain('The time is cancelled. Your post is a draft again.');
    expect(document.activeElement?.id).toBe('publish-standing-heading');
    TestBed.resetTestingModule();

    const live = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ status: 'published', firstPublishedAt: '2026-11-01T12:00:00Z' }),
      };
      publishedAt(posts, 'apple-pie', 'apple-pie');
    });
    panel = await openPanel(live);
    expect(panel.querySelector('pp-radio-group')).toBeNull();
    expect(panel.querySelector('a.link')?.getAttribute('href')).toBe(
      'https://apple-pie.pantrypress.app/apple-pie/',
    );
    live.button('Take it down…', panel).click();
    await live.settle();
    const question = dialogNamed(live, 'Take this post down?');
    expect(ofKind(live, 'unpublish')).toEqual([]);
    live.button('Take it down', question).click();
    await live.settle();
    expect(ofKind(live, 'unpublish')).toHaveLength(1);
    expect(toasts().at(-1)).toMatch(/^Your post is taken down\./);
  });

  it("offers an Author submit for review in place of publishing, and shows a reviewer's note as written", async () => {
    const page = await open(
      EDITOR_URL,
      (posts) => {
        posts.getAnswer = {
          ok: true,
          status: 200,
          value: postDetail({ review: 'returned', reviewNote: 'Add a photo.\nAnd a tip.' }),
        };
      },
      { ...APPLE, role: 'author', reviewRequired: true },
    );
    expect(page.notices().join(' ')).toContain('A reviewer sent this post back');
    expect(page.main().querySelector('.note-text')?.textContent).toBe('Add a photo.\nAnd a tip.');

    const panel = await openPanel(page);
    expect(panel.querySelector('h2')?.textContent?.trim()).toBe('Submit for review');
    expect(() => page.button('Publish now', panel)).toThrow();
    expect(panel.querySelector('pp-radio-group')).toBeNull();
    page.button('Submit again', panel).click();
    await page.settle();

    expect(ofKind(page, 'submit')).toEqual([
      { kind: 'submit', version: 'AAAAAAAAB9A=', key: expect.stringMatching(/^post-submit-/) },
    ]);
    expect(toasts().at(-1)).toBe(
      'Sent for review. An editor or owner of this blog will look at it.',
    );
    expect(words(page.root().querySelector('pp-page-header')!)).toContain('Waiting for review');
  });

  it('turns to submitting when the blog starts asking for review mid-session', async () => {
    const page = await open(
      EDITOR_URL,
      (posts) =>
        posts.actionAnswers.push({
          ok: false,
          problem: { status: 403, code: 'review-required', title: 'Review first.' },
        }),
      { ...APPLE, role: 'author' },
    );
    const panel = await openPanel(page);
    page.button('Publish now', panel).click();
    await page.settle();

    expect(words(panel)).toContain('Submit it for review instead.');
    expect(page.button('Submit for review', panel)).toBeDefined();
  });

  it('lets a reviewer approve a submitted post, or send it back with a note', async () => {
    const submitted = () =>
      ({
        ok: true,
        status: 200,
        value: postDetail({ review: 'submitted', reviewChangedAt: '2026-11-30T12:00:00Z' }),
      }) as const;
    const page = await open(EDITOR_URL, (posts) => (posts.getAnswer = submitted()));
    let panel = await openPanel(page);
    expect(words(panel)).toContain('Waiting for review since');
    page.button('Send back', panel).click();
    await page.settle();
    const question = dialogNamed(page, 'Send this post back?');
    await page.type(boxIn(question, 'Note to the writer'), 'Add a photo.\nThanks!');
    page.button('Send back', question).click();
    await page.settle();
    expect(ofKind(page, 'return')).toEqual([
      expect.objectContaining({ body: { note: 'Add a photo.\nThanks!' } }),
    ]);
    expect(toasts().at(-1)).toBe('Sent back to its writer.');
    TestBed.resetTestingModule();

    const again = await open(EDITOR_URL, (posts) => (posts.getAnswer = submitted()));
    panel = await openPanel(again);
    again.button('Approve and publish', panel).click();
    await again.settle();
    expect(ofKind(again, 'approve')).toEqual([
      { kind: 'approve', version: 'AAAAAAAAB9A=', key: expect.stringMatching(/^post-approve-/) },
    ]);
    expect(toasts().at(-1)).toBe('Approved and published.');
  });

  it('says plainly that a schedule was missed, and offers publishing now', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({
          status: 'scheduled',
          scheduledAt: new Date(Date.now() - 60 * 60 * 1000).toISOString(),
        }),
      };
    });
    expect(page.notices().join(' ')).toContain("This post didn't publish at its time");
    expect(words(page.root().querySelector('pp-page-header')!)).toContain('Missed its time');

    page.button('See what to do').click();
    await page.settle();
    const panel = drawer(page);
    expect(words(panel)).toContain('Nothing stops it now.');
    expect(page.button('Publish now', panel)).toBeDefined();
  });

  it('says that the address readers last used will lead to the post', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({
          status: 'published',
          slug: 'deep-apple-pie',
          firstPublishedAt: '2026-11-01T12:00:00Z',
        }),
      };
      publishedAt(posts, 'apple-pie', 'deep-apple-pie');
    });
    const panel = await openPanel(page);
    expect(words(panel)).toContain(
      "Readers last found this post at apple-pie.pantrypress.app/apple-pie/. Once it's published at its new address, the old one leads there.",
    );
    // The live address is where readers find it, never the one being edited.
    expect(panel.querySelector('a.link')?.getAttribute('href')).toBe(
      'https://apple-pie.pantrypress.app/apple-pie/',
    );
    page.button('Publish changes', panel).click();
    await page.settle();
    expect(toasts().at(-1)).toBe('Your changes are published. Its old address now leads here.');
  });

  it('never calls a schedule missed until the server, asked after its time, still holds it', async () => {
    const due = new Date(Date.now() + 60_000).toISOString();
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ status: 'scheduled', scheduledAt: due }),
      };
    });
    // Its time came while the screen was open, and it was published.
    page.posts.getAnswer = {
      ok: true,
      status: 200,
      value: postDetail({ version: 'v-worker', status: 'publishing' }),
    };
    await vi.advanceTimersByTimeAsync(4 * 60_000);
    await page.settle();

    expect(page.notices().join(' ')).not.toContain("didn't publish");
    expect(words(page.root().querySelector('pp-page-header')!)).toContain('Publishing…');
  });

  it('says a schedule was missed once its time passes and the server still holds it', async () => {
    const due = new Date(Date.now() + 60_000).toISOString();
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ status: 'scheduled', scheduledAt: due }),
      };
    });
    expect(page.notices().join(' ')).not.toContain("didn't publish");
    const reads = page.posts.reads;
    await vi.advanceTimersByTimeAsync(4 * 60_000);
    await page.settle();

    expect(page.notices().join(' ')).toContain("This post didn't publish at its time");
    // Asked once after its time, and not again once the answer is known.
    expect(page.posts.reads).toBe(reads + 1);
  });

  it('keeps what is typed after the drawer closes on a slow publish, and saves it at the version published', async () => {
    const page = await open(EDITOR_URL);
    const panel = await openPanel(page);
    let letGo: () => void = () => undefined;
    page.posts.hold = new Promise((resolve) => (letGo = resolve));
    page.button('Publish now', panel).click();
    await page.settle();
    panel.querySelector('dialog')!.close();
    await page.settle();

    await page.type(page.input('Excerpt'), 'Typed while it was on its way.');
    await page.pause();
    // Nothing is saved at a version the publish is about to move.
    expect(page.posts.saves).toEqual([]);
    letGo();
    await page.settle();
    await page.pause();

    expect(page.posts.saves.map((save) => save.version)).toEqual(['AAAAAAAAB9A=p']);
    expect(page.input('Excerpt').value).toBe('Typed while it was on its way.');
    expect(page.notices().join(' ')).not.toContain('changed somewhere else');
  });

  it('says a refusal in a toast when the drawer was closed before it came', async () => {
    const page = await open(EDITOR_URL, (posts) =>
      posts.actionAnswers.push({
        ok: false,
        problem: { status: 403, code: 'email-not-verified', title: 'Confirm your address first.' },
      }),
    );
    const panel = await openPanel(page);
    let letGo: () => void = () => undefined;
    page.posts.hold = new Promise((resolve) => (letGo = resolve));
    page.button('Publish now', panel).click();
    await page.settle();
    panel.querySelector('dialog')!.close();
    letGo();
    await page.settle();

    expect(toasts().at(-1)).toBe('Confirm your address first.');
  });

  it('says a publish went through when its answer could not be read, and carries on from the post', async () => {
    const page = await open(EDITOR_URL, (posts) =>
      posts.actionAnswers.push({
        ok: false,
        problem: { status: 200, code: 'unexpected-error', title: 'Something went wrong.' },
      }),
    );
    const panel = await openPanel(page);
    page.posts.getAnswer = {
      ok: true,
      status: 200,
      value: postDetail({ version: 'v-landed', status: 'publishing' }),
    };
    page.button('Publish now', panel).click();
    await page.settle();
    await vi.advanceTimersByTimeAsync(1);
    await page.settle();

    expect(toasts().at(-1)).toBe('That went through. Your post is shown as it is now.');
    expect(words(page.root().querySelector('pp-page-header')!)).toContain('Publishing…');
  });

  it('says nothing was done, and how long to wait, after too many tries', async () => {
    const page = await open(EDITOR_URL, (posts) =>
      posts.actionAnswers.push({
        ok: false,
        problem: { status: 429, code: 'rate-limited', title: 'Too many.', retryAfter: 40 },
      }),
    );
    const panel = await openPanel(page);
    page.button('Publish now', panel).click();
    await page.settle();

    expect(words(panel)).toContain('nothing was done. Try again in 40 seconds.');
  });

  it('takes the person to a refused time', async () => {
    const page = await open(EDITOR_URL, (posts) =>
      posts.actionAnswers.push({
        ok: false,
        problem: {
          status: 400,
          code: 'validation-failed',
          title: 'x',
          errors: { time: ['That time has already come.'] },
        },
      }),
    );
    const panel = await openPanel(page);
    await choose(page, panel, 'Later');
    page.button('Schedule', panel).click();
    await page.settle();
    await vi.advanceTimersByTimeAsync(1);

    expect(words(panel)).toContain('That time has already come.');
    expect(document.activeElement).toBe(boxIn(panel, 'Time (Chicago time)'));
  });

  it('reads the newest copy when the check was of another save', async () => {
    const page = await open(EDITOR_URL);
    page.posts.getAnswer = {
      ok: true,
      status: 200,
      value: postDetail({ version: 'v-approved', status: 'publishing' }),
    };
    const panel = await openPanel(page);

    expect(words(panel)).toContain('on its way to your blog');
    expect(ofKind(page, 'readiness')).toHaveLength(2);
  });

  it('reads the post again when someone else answered the review', async () => {
    const page = await open(EDITOR_URL, (posts) => {
      posts.getAnswer = {
        ok: true,
        status: 200,
        value: postDetail({ review: 'submitted', reviewChangedAt: '2026-11-30T12:00:00Z' }),
      };
      posts.actionAnswers.push({
        ok: false,
        problem: { status: 409, code: 'post-not-submitted', title: 'No.' },
      });
    });
    const panel = await openPanel(page);
    page.posts.getAnswer = {
      ok: true,
      status: 200,
      value: postDetail({ version: 'v2', review: 'returned', reviewNote: 'Shorter.' }),
    };
    page.button('Approve and publish', panel).click();
    await page.settle();

    expect(words(panel)).toContain('This review was already answered.');
    expect(page.button('Publish now', panel)).toBeDefined();
  });

  it('lets an Author who may publish ask for a review first, and take their own live post down while one is asked for', async () => {
    const page = await open(EDITOR_URL, undefined, { ...APPLE, role: 'author' });
    let panel = await openPanel(page);
    page.button('Ask for a review first', panel).click();
    await page.settle();
    expect(ofKind(page, 'submit')).toHaveLength(1);
    TestBed.resetTestingModule();

    const live = await open(
      EDITOR_URL,
      (posts) => {
        posts.getAnswer = {
          ok: true,
          status: 200,
          value: postDetail({ status: 'published', firstPublishedAt: '2026-11-01T12:00:00Z' }),
        };
      },
      { ...APPLE, role: 'author', reviewRequired: true },
    );
    panel = await openPanel(live);
    expect(live.button('Take it down…', panel)).toBeDefined();
  });

  it('has no accessibility violations with the panel open', async () => {
    const page = await open(EDITOR_URL, (posts) =>
      posts.readinessAnswers.push({
        ok: true,
        status: 200,
        value: { ...READY, ready: false, items: [readinessItem({ severity: 'blocking' })] },
      }),
    );
    const panel = await openPanel(page);
    await choose(page, panel, 'Later');
    const result = await axe.run(panel, { rules: { 'color-contrast': { enabled: false } } });
    expect(
      result.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`),
    ).toEqual([]);
  });
});

describe("a reviewer's queue in the post list (PP5.17 hand-off)", () => {
  const summary = {
    id: POST_ID,
    version: 'v',
    title: 'Apple pie',
    slug: 'apple-pie',
    excerpt: null,
    authorId: ACCOUNT,
    authorName: 'Robin Baker',
    status: 'draft' as const,
    scheduledAt: null,
    firstPublishedAt: null,
    updatedOn: null,
    deletedAt: null,
    review: 'submitted' as const,
    reviewChangedAt: '2026-11-30T12:00:00Z',
    createdAt: '2026-11-26T12:00:00Z',
    updatedAt: '2026-11-26T12:00:00Z',
  };

  it('offers an Editor the posts waiting for review, kept in the address', async () => {
    const page = await open('/dashboard/sites/apple-pie/posts', (posts) => {
      posts.listAnswer = { ok: true, status: 200, value: { items: [summary], nextCursor: null } };
    });
    expect(page.posts.listed).toEqual([{}]);
    expect(page.main().textContent).toContain('Waiting for review');

    const tab = [...page.main().querySelectorAll<HTMLButtonElement>('[role="tab"]')].find(
      (b) => b.textContent?.trim() === 'Waiting for review',
    )!;
    tab.click();
    await page.settle();

    expect(page.router.url).toBe('/dashboard/sites/apple-pie/posts?review=submitted');
    expect(page.posts.listed.at(-1)).toEqual({ review: 'submitted' });
  });

  it("never sends one list's place with the other, even after a failed try", async () => {
    const page = await open('/dashboard/sites/apple-pie/posts', (posts) => {
      posts.listAnswer = { ok: true, status: 200, value: { items: [summary], nextCursor: 'c2' } };
    });
    page.button('Next', page.main()).click();
    await page.settle();
    expect(page.posts.listed.at(-1)).toEqual({ cursor: 'c2' });

    page.posts.listAnswer = {
      ok: false,
      problem: { status: 0, code: 'unreachable', title: 'No.' },
    };
    await page.router.navigateByUrl('/dashboard/sites/apple-pie/posts?review=submitted');
    await page.settle();
    page.button('Try again', page.main()).click();
    await page.settle();

    expect(page.posts.listed.slice(-2)).toEqual([{ review: 'submitted' }, { review: 'submitted' }]);
  });

  it('calls a post whose time passed missed, not scheduled', async () => {
    const page = await open('/dashboard/sites/apple-pie/posts', (posts) => {
      posts.listAnswer = {
        ok: true,
        status: 200,
        value: {
          items: [{ ...summary, status: 'scheduled', scheduledAt: '2026-01-01T12:00:00Z' }],
          nextCursor: null,
        },
      };
    });

    expect(page.main().textContent).toContain('Missed its time');
  });

  it('gives an Author no queue, whatever the address says', async () => {
    const page = await open('/dashboard/sites/apple-pie/posts?review=submitted', () => undefined, {
      ...APPLE,
      role: 'author',
    });

    // An Author has the trash like anybody (PP5.22), and no reviewer's queue whatever the address asks for.
    expect(
      [...page.main().querySelectorAll('[role="tab"]')].map((tab) => tab.textContent?.trim()),
    ).toEqual(['All posts', 'Trash']);
    expect(page.posts.listed).toEqual([{}]);
  });
});
