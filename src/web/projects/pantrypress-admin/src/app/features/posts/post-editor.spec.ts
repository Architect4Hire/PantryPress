import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import axe from 'axe-core';
import type { ApiResult } from '../../core/api/api-problem';
import { DocumentLoad } from '../../core/navigation/document-load';
import {
  type PostContent,
  type PostDetail,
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
  restored = 0;

  list = () => Promise.resolve(this.listAnswer);
  get = () => Promise.resolve(this.getAnswer);
  create = (_slug: string, content: PostContent, key: string) => {
    this.saves.push({ kind: 'create', content, key });
    return Promise.resolve(
      this.answers.shift() ?? { ok: true as const, status: 201, value: this.echo(content, 'v1') },
    );
  };
  update = (_slug: string, _id: string, version: string, content: PostContent, key: string) => {
    this.saves.push({ kind: 'update', version, content, key });
    return Promise.resolve(
      this.answers.shift() ?? {
        ok: true as const,
        status: 200,
        value: this.echo(content, `${version}+`),
      },
    );
  };
  restore = () => {
    this.restored++;
    this.getAnswer = { ok: true, status: 200, value: postDetail({ deletedAt: null }) };
    return Promise.resolve({ ok: true as const, status: 204, value: undefined });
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
    return postDetail({
      version,
      title: content.title,
      slug: content.slug ?? 'apple-pie',
      excerpt: content.excerpt,
      body: content.body,
      seoTitle: content.seoTitle,
      metaDescription: content.metaDescription,
      canonicalUrl: content.canonicalUrl,
      categories: named(content.categoryIds),
      tags: named(content.tagIds),
    });
  }
}

class FakeSites {
  get(slug: string) {
    return Promise.resolve(
      slug === APPLE.slug
        ? { ok: true as const, status: 200, value: APPLE }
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

async function open(url: string, prepare: (posts: FakePosts) => void = () => undefined) {
  const posts = new FakePosts();
  prepare(posts);
  TestBed.configureTestingModule({
    providers: [
      { provide: PostsClient, useValue: posts },
      { provide: RecipesClient, useValue: { get: () => new Promise(() => undefined) } },
      { provide: SitesClient, useValue: new FakeSites() },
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
    expect(page.main().textContent).toContain('Written by you.');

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
    expect(empty.main().textContent).toContain('No posts yet');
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
