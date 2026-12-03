import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PpToaster, PpToastOptions } from '@pantrypress/ui';
import axe from 'axe-core';
import { ApiResult } from '../../core/api/api-problem';
import { DocumentLoad } from '../../core/navigation/document-load';
import {
  PostDetail,
  PostListQuery,
  PostsClient,
  PostSummary,
  PostSummaryPage,
} from '../../core/posts/posts-client';
import { AccountClient } from '../../core/session/account-client';
import { SessionClient, SessionView } from '../../core/session/session-client';
import { SiteDetail, SiteRole, SitesClient } from '../../core/sites/sites-client';
import dashboardRoutes from '../dashboard/dashboard.routes';

@Component({ template: '<h1>Sign in</h1>' })
class SignInStandIn {}

const VIEW: SessionView = {
  stage: 'complete',
  accountId: '7f1f5c9a-1d2b-4c3d-9e4f-5a6b7c8d9e0f',
  email: 'cook@example.test',
  emailVerified: true,
  secondFactorVerified: false,
};

const site = (role: SiteRole): SiteDetail => ({
  slug: 'apple-pie',
  name: 'Apple Pie Club',
  tagline: '',
  status: 'live',
  role,
  host: 'apple-pie.pantrypress.app',
  timeZone: 'America/Chicago',
  reviewRequired: false,
  locale: 'en-US',
  createdAt: '2026-10-01T12:00:00Z',
});

const post = (id: string, title: string, extra: Partial<PostSummary> = {}): PostSummary => ({
  id,
  version: 'AAAAAAAAB9A=',
  title,
  slug: title.toLowerCase().replaceAll(' ', '-'),
  excerpt: null,
  authorId: '7f1f5c9a-1d2b-4c3d-9e4f-5a6b7c8d9e0f',
  authorName: 'Sam Crumb',
  status: 'draft',
  scheduledAt: null,
  firstPublishedAt: null,
  updatedOn: null,
  deletedAt: null,
  review: 'none',
  reviewChangedAt: null,
  createdAt: '2026-11-14T18:00:00Z',
  updatedAt: '2026-11-14T18:30:00Z',
  ...extra,
});

const TART = post('p1', 'Lemon tart');
const GALETTE = post('p2', 'Plum galette', { authorName: 'Robin Baker' });
const LIVE = post('p3', 'Rye bread', {
  status: 'published',
  firstPublishedAt: '2026-11-01T12:00:00Z',
});

/** A post as the put-back answers with it (PP5.21): the detail, of which the list reads the address. */
const detail = (slug: string): PostDetail => ({
  id: 'p1',
  version: 'AAAAAAAAB9E=',
  title: 'Lemon tart',
  slug,
  excerpt: null,
  body: { version: 1, doc: { type: 'doc', content: [{ type: 'paragraph' }] } },
  authorId: VIEW.accountId,
  authorName: 'Sam Crumb',
  seoTitle: null,
  metaDescription: null,
  canonicalUrl: null,
  featuredImage: null,
  pinnableImage: null,
  status: 'draft',
  scheduledAt: null,
  firstPublishedAt: null,
  updatedOn: null,
  deletedAt: null,
  review: 'none',
  reviewNote: null,
  reviewChangedAt: null,
  categories: [],
  tags: [],
  createdAt: '2026-11-14T18:00:00Z',
  updatedAt: '2026-11-14T18:30:00Z',
  revision: null,
});

function refused<T>(
  status: number,
  code: string,
  title: string,
  errors?: Record<string, string[]>,
): ApiResult<T> {
  return { ok: false, problem: { status, code, title, ...(errors ? { errors } : {}) } };
}

const page = (
  items: PostSummary[],
  nextCursor: string | null = null,
): ApiResult<PostSummaryPage> => ({
  ok: true,
  status: 200,
  value: { items, nextCursor },
});

/** Answers from a queue a test fills; an empty queue answers the fallback. */
class Calls<T> {
  readonly made: unknown[][] = [];
  private readonly queue: T[] = [];
  constructor(private readonly fallback: (args: unknown[]) => T) {}
  answer(...answers: T[]): void {
    this.queue.push(...answers);
  }
  take(args: unknown[]): Promise<T> {
    this.made.push(args);
    return Promise.resolve(this.queue.shift() ?? this.fallback(args));
  }
}

class FakePosts {
  readonly listCalls = new Calls<ApiResult<PostSummaryPage>>(() => page([TART, GALETTE]));
  readonly deleteCalls = new Calls<ApiResult<void>>(() => ({
    ok: true,
    status: 204,
    value: undefined,
  }));
  readonly restoreCalls = new Calls<ApiResult<PostDetail>>(() => ({
    ok: true,
    status: 200,
    value: detail('lemon-tart'),
  }));
  list(...args: unknown[]) {
    return this.listCalls.take(args);
  }
  delete(...args: unknown[]) {
    return this.deleteCalls.take(args);
  }
  restore(...args: unknown[]) {
    return this.restoreCalls.take(args);
  }
  /** What each list call asked for. */
  queries(): PostListQuery[] {
    return this.listCalls.made.map((args) => args[1] as PostListQuery);
  }
}

class FakeSites {
  constructor(private readonly detail: SiteDetail) {}
  get(slug: string): Promise<ApiResult<SiteDetail>> {
    return Promise.resolve(
      slug === this.detail.slug
        ? { ok: true, status: 200, value: this.detail }
        : refused(404, 'site-not-found', 'No site.'),
    );
  }
  list() {
    return Promise.resolve({ ok: true, status: 200, value: { items: [], nextCursor: null } });
  }
}

class FakeSessions {
  readonly session = signal<SessionView | null>(VIEW);
  signOut() {
    return Promise.resolve({ ok: true, status: 204, value: undefined });
  }
}

async function open(
  url: string,
  options: { role?: SiteRole; prepare?: (posts: FakePosts) => void } = {},
) {
  const posts = new FakePosts();
  options.prepare?.(posts);
  TestBed.configureTestingModule({
    providers: [
      { provide: PostsClient, useValue: posts },
      { provide: SitesClient, useValue: new FakeSites(site(options.role ?? 'author')) },
      { provide: SessionClient, useValue: new FakeSessions() },
      { provide: AccountClient, useValue: {} },
      { provide: DocumentLoad, useValue: { to: () => undefined } },
      provideRouter([
        { path: 'sign-in', component: SignInStandIn },
        { path: 'dashboard', children: dashboardRoutes },
      ]),
    ],
  });
  const toaster = TestBed.inject(PpToaster);
  const toasts: PpToastOptions[] = [];
  vi.spyOn(toaster, 'show').mockImplementation((shown) => {
    toasts.push(shown);
    return toasts.length;
  });
  const harness = await RouterTestingHarness.create();
  const router = TestBed.inject(Router);
  const settle = async () => {
    for (let i = 0; i < 4; i += 1) {
      await harness.fixture.whenStable();
      harness.fixture.detectChanges();
    }
    // What a question left to say is said after its close has run (PP5.22), so the timers are let out too.
    await new Promise((resolve) => setTimeout(resolve, 0));
    harness.fixture.detectChanges();
  };
  await router.navigateByUrl(url);
  await settle();
  const root = () => harness.routeNativeElement as HTMLElement;
  const main = () => root().querySelector('main') as HTMLElement;
  const named = (name: string) =>
    [...main().querySelectorAll<HTMLButtonElement>('button')].find(
      (b) => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name,
    );
  return {
    posts,
    toasts,
    settle,
    root,
    main,
    url: () => router.url,
    titles: () => [...main().querySelectorAll('.post .title')].map((t) => t.textContent?.trim()),
    metas: () =>
      [...main().querySelectorAll('.post .meta')].map((m) =>
        m.textContent?.replace(/\s+/g, ' ').trim(),
      ),
    tabs: () => [...main().querySelectorAll('[role="tab"]')].map((t) => t.textContent?.trim()),
    button: (name: string) => {
      const match = named(name);
      if (!match) {
        throw new Error(`No button named '${name}'.`);
      }
      return match;
    },
    maybe: named,
    dialog: () => root().querySelector<HTMLElement>('dialog[open]'),
    dialogButton: (name: string) => {
      const match = [
        ...(root().querySelectorAll<HTMLButtonElement>('dialog[open] button') ?? []),
      ].find((b) => b.textContent?.trim() === name);
      if (!match) {
        throw new Error(`No dialog button named '${name}'.`);
      }
      return match;
    },
    search: () =>
      main().querySelector<HTMLInputElement>('pp-search-field input') as HTMLInputElement,
    press: async (button: HTMLElement) => {
      button.click();
      await settle();
    },
    go: async (to: string) => {
      await router.navigateByUrl(to);
      await settle();
    },
  };
}

const POSTS = '/dashboard/sites/apple-pie/posts';

/** jsdom has no `showModal()`: opened and closed as a browser does, for these specs only. */
let undoDialog: () => void = () => undefined;

beforeEach(() => {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const had = { showModal: proto['showModal'], close: proto['close'] };
  proto['showModal'] = function (this: HTMLDialogElement) {
    this.setAttribute('open', '');
  };
  proto['close'] = function (this: HTMLDialogElement) {
    if (this.hasAttribute('open')) {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    }
  };
  undoDialog = () => {
    proto['showModal'] = had.showModal;
    proto['close'] = had.close;
  };
});

afterEach(() => undoDialog());

describe('the post list (PP5.11, PP5.18, PP5.22)', () => {
  it('lists the first page, with the trash beside it and no reviewer queue for an author', async () => {
    const view = await open(POSTS);
    expect(view.main().querySelector('h1')?.textContent?.trim()).toBe('Posts');
    expect(document.title).toBe('Posts - Apple Pie Club - PantryPress');
    expect(view.tabs()).toEqual(['All posts', 'Trash']);
    expect(view.titles()).toEqual(['Lemon tart', 'Plum galette']);
    expect(view.posts.queries()[0]).toEqual({});
  });

  it('gives an editor the reviewer queue, and names who each post is by', async () => {
    const view = await open(POSTS, { role: 'editor' });
    expect(view.tabs()).toEqual(['All posts', 'Waiting for review', 'Trash']);
    // The dot between them is a character of its own, hidden from what is read out, and spaced by its margin - so the
    // DOM text has no spaces around it and a screen reader reads the date straight into the name.
    expect(view.metas()).toEqual([
      'Edited Nov 14, 2026·by Sam Crumb',
      'Edited Nov 14, 2026·by Robin Baker',
    ]);
  });

  // An author's posts are all their own, so naming the writer on every row would say nothing (PP5.20's hand-off).
  it('never names the writer for an author', async () => {
    const view = await open(POSTS);
    expect(view.metas()).toEqual(['Edited Nov 14, 2026', 'Edited Nov 14, 2026']);
  });

  it('reads the tab and the search from the address, and asks the server for exactly those', async () => {
    const view = await open(`${POSTS}?deleted=true&q=lemon`);
    expect(view.posts.queries()[0]).toEqual({ deleted: true, search: 'lemon' });
    expect(view.search().value).toBe('lemon');
  });

  it('searches by title through the address, and clears it again', async () => {
    const view = await open(POSTS, {
      prepare: (p) =>
        p.listCalls.answer(page([TART, GALETTE]), page([TART]), page([TART, GALETTE])),
    });
    const box = view.search();
    box.value = 'lemon';
    box.dispatchEvent(new Event('input'));
    await view.press(view.button('Search'));

    expect(view.url()).toBe(`${POSTS}?q=lemon`);
    expect(view.posts.queries().at(-1)).toEqual({ search: 'lemon' });
    expect(view.titles()).toEqual(['Lemon tart']);

    // Emptying the box says so at once, so the whole list comes back without another press.
    box.value = '';
    box.dispatchEvent(new Event('input'));
    await view.settle();
    expect(view.url()).toBe(POSTS);
  });

  it('says so when a search matches nothing, and offers to clear it', async () => {
    const view = await open(`${POSTS}?q=nothing`, { prepare: (p) => p.listCalls.answer(page([])) });
    expect(view.main().textContent).toContain('No posts match');
    await view.press(view.button('Show all posts'));
    expect(view.url()).toBe(POSTS);
  });

  it('says in the API’s words when it would not take the search', async () => {
    const view = await open(`${POSTS}?q=${'a'.repeat(200)}`, {
      prepare: (p) =>
        p.listCalls.answer(
          refused(400, 'validation-failed', 'Check it.', {
            search: ['Search for up to 100 characters.'],
          }),
        ),
    });
    expect(view.main().textContent).toContain('Search for up to 100 characters.');
    expect(view.titles()).toEqual([]);
  });

  // PP5.18's rule, kept as the trash joins the tabs: a cursor lives only as long as the list it came from.
  it('never carries a cursor from one list to another', async () => {
    const view = await open(POSTS, {
      prepare: (p) => p.listCalls.answer(page([TART], 'cursor-2'), page([GALETTE])),
    });
    await view.press(view.button('Next'));
    expect(view.posts.queries().at(-1)).toEqual({ cursor: 'cursor-2' });
    await view.go(`${POSTS}?deleted=true`);
    expect(view.posts.queries().at(-1)).toEqual({ deleted: true });
  });

  describe('deleting a post (PP5.22)', () => {
    it('asks first, and changes nothing when the question is cancelled', async () => {
      const view = await open(POSTS);
      await view.press(view.button('Delete Lemon tart'));
      expect(view.dialog()?.textContent).toContain('Move this post to the trash?');
      expect(view.dialog()?.textContent).toContain('Lemon tart');
      await view.press(view.dialogButton('Cancel'));
      expect(view.dialog()).toBeNull();
      expect(view.posts.deleteCalls.made).toEqual([]);
    });

    it('moves it to the trash, offers Undo, and reads the list again', async () => {
      const view = await open(POSTS, {
        prepare: (p) => p.listCalls.answer(page([TART, GALETTE]), page([GALETTE])),
      });
      await view.press(view.button('Delete Lemon tart'));
      await view.press(view.dialogButton('Move to trash'));

      expect(view.posts.deleteCalls.made[0]?.slice(0, 2)).toEqual(['apple-pie', 'p1']);
      expect(view.toasts[0]?.message).toBe('“Lemon tart” is in the trash.');
      expect(view.toasts[0]?.action?.label).toBe('Undo');
      expect(view.titles()).toEqual(['Plum galette']);
      // The row has gone, so focus waits on the list rather than on a button that is no longer there.
      expect(document.activeElement?.tagName).toBe('PP-LIST');

      view.toasts[0]?.action?.run();
      await view.settle();
      expect(view.posts.restoreCalls.made[0]?.slice(0, 2)).toEqual(['apple-pie', 'p1']);
      expect(view.toasts.at(-1)?.message).toBe('“Lemon tart” is back in your posts.');
    });

    // One press, one key; a second press is its own (PP1.9).
    it('sends a key of its own with each press', async () => {
      const view = await open(POSTS);
      await view.press(view.button('Delete Lemon tart'));
      await view.press(view.dialogButton('Move to trash'));
      await view.press(view.button('Delete Plum galette'));
      await view.press(view.dialogButton('Move to trash'));
      const keys = view.posts.deleteCalls.made.map((args) => args[2]);
      expect(keys[0]).not.toBe(keys[1]);
      expect(keys.every((key) => typeof key === 'string' && key.startsWith('post-delete-'))).toBe(
        true,
      );
    });

    it('tells a post readers see to be taken down first, and deletes nothing', async () => {
      const view = await open(POSTS, { prepare: (p) => p.listCalls.answer(page([LIVE])) });
      await view.press(view.button('Delete Rye bread'));
      expect(view.dialog()?.textContent).toContain('Take this post down first');
      expect(view.dialog()?.textContent).toContain('Readers can see this post.');
      expect(
        [...(view.dialog()?.querySelectorAll('a') ?? [])].map((a) => a.getAttribute('href')),
      ).toEqual([`${POSTS}/p3`]);
      expect(view.maybe('Move to trash')).toBeUndefined();
      await view.press(view.dialogButton('Not now'));
      expect(view.posts.deleteCalls.made).toEqual([]);
    });

    // Published in another tab since this list was read: the server's own words say what to do.
    it('says in the API’s words when the post is no longer a draft', async () => {
      const view = await open(POSTS, {
        prepare: (p) =>
          p.deleteCalls.answer(
            refused(
              409,
              'post-not-draft',
              'Readers see this post, or soon will. Unpublish it, or cancel its scheduled time, then delete it.',
            ),
          ),
      });
      await view.press(view.button('Delete Lemon tart'));
      await view.press(view.dialogButton('Move to trash'));
      expect(view.toasts[0]?.tone).toBe('danger');
      expect(view.toasts[0]?.message).toContain('Unpublish it');
    });
  });

  describe('the trash (PP5.22, PP5.21)', () => {
    const trashed = post('p1', 'Lemon tart', { deletedAt: '2026-11-15T09:00:00Z' });

    it('puts a post back at its own address, with no question to answer', async () => {
      const view = await open(`${POSTS}?deleted=true`, {
        prepare: (p) => p.listCalls.answer(page([trashed]), page([])),
      });
      await view.press(view.button('Put back Lemon tart'));

      expect(view.posts.restoreCalls.made[0]?.length).toBe(3);
      expect(view.toasts[0]?.message).toBe('“Lemon tart” is back in your posts.');
      expect(view.main().textContent).toContain('Nothing in the trash');
    });

    // PP5.21: its own address went to another post while it was in the trash, so a nearby one is the way back.
    it('asks before taking another address, then says where the post landed', async () => {
      const view = await open(`${POSTS}?deleted=true`, {
        prepare: (p) => {
          p.listCalls.answer(page([trashed]), page([]));
          p.restoreCalls.answer(
            refused(
              409,
              'post-slug-taken',
              'Another post already uses that web address. Pick a different one.',
            ),
            { ok: true, status: 200, value: detail('lemon-tart-2') },
          );
        },
      });
      await view.press(view.button('Put back Lemon tart'));

      expect(view.dialog()?.textContent).toContain('Put it back at another address?');
      expect(view.toasts).toEqual([]);
      await view.press(view.dialogButton('Put it back'));

      expect(view.posts.restoreCalls.made[1]?.[3]).toEqual({ derive: true });
      expect(view.toasts[0]?.message).toBe('“Lemon tart” is back, at /lemon-tart-2/.');
    });

    // The Undo of a delete is the same request as the Trash tab's own, so a lost address asks the same question there.
    it('asks the same question when a delete’s Undo finds the address gone', async () => {
      const view = await open(POSTS, {
        prepare: (p) => {
          p.restoreCalls.answer(
            refused(
              409,
              'post-slug-taken',
              'Another post already uses that web address. Pick a different one.',
            ),
            { ok: true, status: 200, value: detail('lemon-tart-2') },
          );
        },
      });
      await view.press(view.button('Delete Lemon tart'));
      await view.press(view.dialogButton('Move to trash'));
      view.toasts[0]?.action?.run();
      await view.settle();

      expect(view.dialog()?.textContent).toContain('Put it back at another address?');
      await view.press(view.dialogButton('Put it back'));
      expect(view.posts.restoreCalls.made[1]?.[3]).toEqual({ derive: true });
      expect(view.toasts.at(-1)?.message).toBe('“Lemon tart” is back, at /lemon-tart-2/.');
    });

    // A put-back the server settled refuses at its `slug` field, not with a code of its own (PP5.21): its title says
    // the same thing for every refused field, so the field's own sentence is what is read out.
    it('reads out what a settled address was refused for, not the title', async () => {
      const view = await open(`${POSTS}?deleted=true`, {
        prepare: (p) => {
          p.listCalls.answer(page([trashed]));
          p.restoreCalls.answer(
            refused(
              409,
              'post-slug-taken',
              'Another post already uses that web address. Pick a different one.',
            ),
            refused(400, 'validation-failed', 'Some of the details need another look.', {
              slug: [
                'Give this post a web address of its own: its old one and the hundred next to it are taken.',
              ],
            }),
          );
        },
      });
      await view.press(view.button('Put back Lemon tart'));
      await view.press(view.dialogButton('Put it back'));

      expect(view.toasts.at(-1)?.tone).toBe('danger');
      expect(view.toasts.at(-1)?.message).toBe(
        'Give this post a web address of its own: its old one and the hundred next to it are taken.',
      );
    });

    it('leaves the post in the trash when the question is cancelled', async () => {
      const view = await open(`${POSTS}?deleted=true`, {
        prepare: (p) => {
          p.listCalls.answer(page([trashed]));
          p.restoreCalls.answer(
            refused(
              409,
              'post-slug-taken',
              'Another post already uses that web address. Pick a different one.',
            ),
          );
        },
      });
      await view.press(view.button('Put back Lemon tart'));
      await view.press(view.dialogButton('Cancel'));
      expect(view.posts.restoreCalls.made.length).toBe(1);
      expect(view.titles()).toEqual(['Lemon tart']);
    });

    it('shows no status pill in the trash, where every post is in the same place', async () => {
      const view = await open(`${POSTS}?deleted=true`, {
        prepare: (p) => p.listCalls.answer(page([trashed])),
      });
      expect(view.main().querySelector('.post pp-status-pill')).toBeNull();
    });

    it('says the trash is empty without offering to write anything in it', async () => {
      const view = await open(`${POSTS}?deleted=true`, {
        prepare: (p) => p.listCalls.answer(page([])),
      });
      expect(view.main().textContent).toContain('Nothing in the trash');
      expect(view.maybe('New post')).toBeUndefined();
    });
  });

  it('offers Try again when the list cannot be read', async () => {
    const view = await open(POSTS, {
      prepare: (p) => p.listCalls.answer(refused(500, 'unexpected', 'Something went wrong.')),
    });
    expect(view.main().textContent).toContain("Your posts couldn't be loaded");
    await view.press(view.button('Try again'));
    expect(view.titles()).toEqual(['Lemon tart', 'Plum galette']);
  });

  it('goes to sign in when the session has ended', async () => {
    const view = await open(POSTS, {
      prepare: (p) => p.listCalls.answer(refused(401, 'session-ended', 'Sign in again.')),
    });
    expect(view.url()).toContain('/sign-in');
  });

  it('has no accessibility violations, with a question open and without', async () => {
    const view = await open(POSTS, { role: 'editor' });
    expect((await axe.run(view.root())).violations.map((v) => v.id)).toEqual([]);
    await view.press(view.button('Delete Lemon tart'));
    expect((await axe.run(view.root())).violations.map((v) => v.id)).toEqual([]);
  });
});
