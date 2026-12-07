import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PpToaster, PpToastOptions } from '@pantrypress/ui';
import axe from 'axe-core';
import { ApiResult } from '../../core/api/api-problem';
import {
  MediaClient,
  type MediaListQuery,
  type MediaPhoto,
  type MediaPhotoChange,
  type MediaPhotoPage,
  type MediaStorageUsage,
  type MediaUploaded,
} from '../../core/media/media-client';
import { PhotoDrafts } from '../../core/media/photo-drafts';
import { DocumentLoad } from '../../core/navigation/document-load';
import { AccountClient } from '../../core/session/account-client';
import { SessionClient, SessionView } from '../../core/session/session-client';
import { SiteDetail, SitesClient } from '../../core/sites/sites-client';
import dashboardRoutes from '../dashboard/dashboard.routes';
import { PHOTO_SAVING } from './photo-details';
import { PHOTO_PAGE, PHOTO_PIXELS } from './photo-library';

@Component({ template: '<h1>Sign in</h1>' })
class SignInStandIn {}

const ME = '7f1f5c9a-1d2b-4c3d-9e4f-5a6b7c8d9e0f';
const SOMEONE = '3c2d1e0f-9a8b-4c7d-8e6f-5a4b3c2d1e0f';
const POST = '5d1c9e2a-7b3f-4c6d-8e9f-0a1b2c3d4e5f';

const VIEW: SessionView = {
  stage: 'complete',
  accountId: ME,
  email: 'cook@example.test',
  emailVerified: true,
  secondFactorVerified: false,
};

const site = (role: SiteDetail['role']): SiteDetail => ({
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

const GiB = 1024 * 1024 * 1024;
const MiB = 1024 * 1024;

function photo(id: string, fileName: string, extra: Partial<MediaPhoto> = {}): MediaPhoto {
  return {
    id,
    fileName,
    type: 'jpeg',
    sizeBytes: 3 * MiB,
    status: 'ready',
    createdAt: new Date(Date.now() - 60_000).toISOString(),
    problem: null,
    width: 4032,
    height: 3024,
    altText: 'A pie cooling on a rack',
    caption: null,
    credit: null,
    focalX: 500,
    focalY: 500,
    uploaderId: ME,
    updatedAt: new Date(Date.now() - 60_000).toISOString(),
    version: '1',
    ...extra,
  };
}

const PIE = photo('11111111-1111-4111-8111-111111111111', 'pie.jpg');
const TART = photo('22222222-2222-4222-8222-222222222222', 'tart.heic', {
  type: 'heic',
  uploaderId: SOMEONE,
  altText: null,
});
const CHECKING = photo('33333333-3333-4333-8333-333333333333', 'crust.png', {
  status: 'staged',
  width: null,
  height: null,
});
const STUCK = photo('44444444-4444-4444-8444-444444444444', 'old.jpg', {
  status: 'staged',
  width: null,
  height: null,
  createdAt: new Date(Date.now() - 3 * 60 * 60 * 1000).toISOString(),
});
const UNSAFE = photo('55555555-5555-4555-8555-555555555555', 'bad.jpg', {
  status: 'rejected',
  problem: 'unsafe',
  width: null,
  height: null,
});

function refused<T>(status: number, code: string, title: string, extra: object = {}): ApiResult<T> {
  return { ok: false, problem: { status, code, title, ...extra } };
}

const ok = <T>(value: T, status = 200): ApiResult<T> => ({ ok: true, status, value });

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

class FakeMedia {
  readonly listCalls = new Calls<ApiResult<MediaPhotoPage>>(() =>
    ok({ items: [PIE, TART], nextCursor: null }),
  );
  readonly storageCalls = new Calls<ApiResult<MediaStorageUsage>>(() =>
    ok({ usedBytes: Math.round(1.2 * GiB), limitBytes: 2 * GiB }),
  );
  readonly getCalls = new Calls<ApiResult<MediaPhoto>>((args) => {
    const found = [PIE, TART, CHECKING, STUCK, UNSAFE].find((p) => p.id === args[1]);
    return found ? ok(found) : refused(404, 'photo-not-found', 'We couldn’t find that photo.');
  });
  readonly updateCalls = new Calls<ApiResult<MediaPhoto>>((args) => {
    const change = args[2] as MediaPhotoChange;
    const base = [PIE, TART].find((p) => p.id === args[1]) ?? PIE;
    return ok({ ...base, ...change, version: String(Number(change.version) + 1) });
  });
  readonly deleteCalls = new Calls<ApiResult<void>>(() => ok(undefined, 204));
  readonly uploadCalls = new Calls<ApiResult<MediaUploaded>>((args) => {
    const file = args[1] as File;
    return ok(
      {
        id: '66666666-6666-4666-8666-666666666666',
        fileName: file.name,
        type: 'jpeg',
        sizeBytes: file.size,
        status: 'staged',
        createdAt: new Date().toISOString(),
      },
      201,
    );
  });
  list(...args: unknown[]) {
    return this.listCalls.take(args);
  }
  storage(...args: unknown[]) {
    return this.storageCalls.take(args);
  }
  get(...args: unknown[]) {
    return this.getCalls.take(args);
  }
  update(...args: unknown[]) {
    return this.updateCalls.take(args);
  }
  delete(...args: unknown[]) {
    return this.deleteCalls.take(args);
  }
  upload(...args: unknown[]) {
    return this.uploadCalls.take(args);
  }
  previewUrl(slug: string, id: string): string {
    return `/api/v1/sites/${slug}/media/${id}/preview`;
  }
  queries(): MediaListQuery[] {
    return this.listCalls.made.map((args) => args[1] as MediaListQuery);
  }
}

class FakeSites {
  constructor(private readonly role: SiteDetail['role']) {}
  get(slug: string): Promise<ApiResult<SiteDetail>> {
    return Promise.resolve(
      slug === 'apple-pie' ? ok(site(this.role)) : refused(404, 'site-not-found', 'No site.'),
    );
  }
  list() {
    return Promise.resolve(ok({ items: [], nextCursor: null }));
  }
}

class FakeSessions {
  readonly session = signal<SessionView | null>(VIEW);
  signOut() {
    return Promise.resolve(ok(undefined, 204));
  }
}

async function open(
  url: string,
  options: { role?: SiteDetail['role']; prepare?: (media: FakeMedia) => void } = {},
) {
  const media = new FakeMedia();
  options.prepare?.(media);
  TestBed.configureTestingModule({
    providers: [
      { provide: MediaClient, useValue: media },
      { provide: SitesClient, useValue: new FakeSites(options.role ?? 'owner') },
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
  vi.spyOn(toaster, 'show').mockImplementation((toast) => {
    toasts.push(toast);
    return toasts.length;
  });
  const harness = await RouterTestingHarness.create();
  const router = TestBed.inject(Router);
  const settle = async () => {
    for (let i = 0; i < 5; i += 1) {
      await harness.fixture.whenStable();
      harness.fixture.detectChanges();
      await new Promise((resolve) => setTimeout(resolve));
    }
  };
  await router.navigateByUrl(url);
  await settle();
  const root = () => harness.routeNativeElement as HTMLElement;
  const main = () => root().querySelector('main') as HTMLElement;
  const buttonIn = (within: ParentNode, name: string) => {
    const match = [...within.querySelectorAll<HTMLButtonElement>('button')].find(
      (b) => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name,
    );
    if (!match) {
      throw new Error(`No button named '${name}'.`);
    }
    return match;
  };
  const drawer = () =>
    document.querySelector<HTMLDialogElement>('ppa-photo-details pp-drawer dialog[open]');
  return {
    media,
    toasts,
    settle,
    main,
    drawer,
    button: (name: string) => buttonIn(main(), name),
    buttonIn,
    url: () => router.url,
    names: () => [...main().querySelectorAll('.photo .name')].map((n) => n.textContent?.trim()),
    pills: () =>
      [...main().querySelectorAll('.photo pp-status-pill')].map((n) => n.textContent?.trim()),
    openPhoto: async (name: string) => {
      const card = [...main().querySelectorAll<HTMLButtonElement>('.photo .open')].find((b) =>
        b.textContent?.includes(name),
      );
      card!.click();
      await settle();
    },
    pick: async (files: File[]) => {
      const input = main().querySelector<HTMLInputElement>('pp-uploader input[type="file"]')!;
      Object.defineProperty(input, 'files', { value: files, configurable: true });
      input.dispatchEvent(new Event('change'));
      await settle();
    },
    go: async (to: string) => {
      await router.navigateByUrl(to);
      await settle();
    },
  };
}

function file(name: string, bytes: number, type = 'image/jpeg'): File {
  const made = new File(['x'], name, { type });
  Object.defineProperty(made, 'size', { value: bytes });
  return made;
}

const LIBRARY = '/dashboard/sites/apple-pie/media';

let restoreDialogs: () => void = () => undefined;

beforeEach(() => {
  // jsdom has no showModal() or close() on <dialog>: they open and close one as a browser does.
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
  restoreDialogs = () => {
    proto['showModal'] = had.showModal;
    proto['close'] = had.close;
  };
  PHOTO_PIXELS.read = () => Promise.resolve({ width: 4000, height: 3000 });
  PHOTO_SAVING.delayMs = 0;
  PHOTO_SAVING.retryMs = 0;
});

afterEach(() => {
  restoreDialogs();
  document.querySelectorAll('dialog').forEach((dialog) => dialog.remove());
  TestBed.inject(PhotoDrafts).clearAll();
  localStorage.clear();
});

describe('the photo library (PP6.9)', () => {
  it("lists the site's photos with their pictures, where each stands, and the storage they use", async () => {
    const view = await open(LIBRARY, {
      prepare: (media) =>
        media.listCalls.answer(
          ok({ items: [PIE, TART, CHECKING, STUCK, UNSAFE], nextCursor: null }),
        ),
    });

    expect(view.main().querySelector('h1')?.textContent?.trim()).toBe('Photos');
    expect(document.title).toBe('Photos - Apple Pie Club - PantryPress');
    expect(view.media.queries()[0]).toEqual({ limit: PHOTO_PAGE, mine: false });
    expect(view.names()).toEqual(['pie.jpg', 'tart.heic', 'crust.png', 'old.jpg', 'bad.jpg']);
    expect(view.pills()).toEqual(['Ready', 'Ready', 'Checking', 'Not checked', "Can't be used"]);
    // Pictures only for ready photos, decoration beside each name.
    const pictures = [...view.main().querySelectorAll<HTMLImageElement>('.photo img')];
    expect(pictures.map((img) => img.getAttribute('src'))).toEqual([
      `/api/v1/sites/apple-pie/media/${PIE.id}/preview`,
      `/api/v1/sites/apple-pie/media/${TART.id}/preview`,
    ]);
    expect(pictures.every((img) => img.getAttribute('alt') === '')).toBe(true);
    // Stuck and refused say what happened, never malware or bytes.
    const messages = [...view.main().querySelectorAll('.photo .message')].map((m) =>
      m.textContent?.trim(),
    );
    expect(messages).toEqual([
      "We couldn't check this photo. Upload it again, or choose another photo.",
      "This file isn't safe to use.",
    ]);
    expect(view.main().textContent).toContain('1.2 GB of 2 GB used');
    expect(view.main().textContent).not.toMatch(/plan|malware|virus/i);
  });

  it('reads its filters from the address and changes them there', async () => {
    const view = await open(`${LIBRARY}?status=ready&mine=true`);
    expect(view.media.queries()[0]).toEqual({ limit: PHOTO_PAGE, status: 'ready', mine: true });

    const select = view.main().querySelector<HTMLSelectElement>('select')!;
    select.value = 'rejected';
    select.dispatchEvent(new Event('change'));
    await view.settle();
    expect(view.url()).toBe(`${LIBRARY}?status=rejected&mine=true`);
    expect(view.media.queries().at(-1)).toEqual({
      limit: PHOTO_PAGE,
      status: 'rejected',
      mine: true,
    });
  });

  it('says when there are no photos, and when none match', async () => {
    const empty = await open(LIBRARY, {
      prepare: (media) => media.listCalls.answer(ok({ items: [], nextCursor: null })),
    });
    expect(empty.main().textContent).toContain('No photos yet');
    TestBed.resetTestingModule();

    const narrowed = await open(`${LIBRARY}?status=rejected`, {
      prepare: (media) => media.listCalls.answer(ok({ items: [], nextCursor: null })),
    });
    expect(narrowed.main().textContent).toContain('No photos match');
    narrowed.button('Show all photos').click();
    await narrowed.settle();
    expect(narrowed.url()).toBe(LIBRARY);
  });

  it('says when the photos could not be loaded, and tries again', async () => {
    const view = await open(LIBRARY, {
      prepare: (media) =>
        media.listCalls.answer(refused(0, 'unreachable', 'We couldn’t reach PantryPress.')),
    });
    expect(view.main().textContent).toContain("Your photos couldn't be loaded");
    view.button('Try again').click();
    await view.settle();
    expect(view.names()).toEqual(['pie.jpg', 'tart.heic']);
  });

  it('still works when the storage cannot be read, and says so', async () => {
    const view = await open(LIBRARY, {
      prepare: (media) =>
        media.storageCalls.answer(refused(503, 'unexpected-error', 'Something went wrong.')),
    });
    expect(view.main().textContent).toContain(
      "How much storage your photos use can't be shown right now",
    );
    expect(view.names()).toEqual(['pie.jpg', 'tart.heic']);
  });

  it('says before sending that photos will not fit, sends the rest, and shows the new photo', async () => {
    const view = await open(LIBRARY, {
      prepare: (media) => {
        media.storageCalls.answer(ok({ usedBytes: 2 * GiB - 10 * MiB, limitBytes: 2 * GiB }));
        media.getCalls.answer(
          ok(
            photo('66666666-6666-4666-8666-666666666666', 'small.jpg', {
              status: 'staged',
              width: null,
              height: null,
            }),
          ),
        );
      },
    });

    await view.pick([file('small.jpg', 6 * MiB), file('big.jpg', 6 * MiB)]);

    expect(view.media.uploadCalls.made.map((args) => (args[1] as File).name)).toEqual([
      'small.jpg',
    ]);
    const notice = view.main().querySelector('pp-notice')!;
    expect(notice.textContent).toContain(
      "big.jpg: it won't fit: your photo storage has 4 MB left.",
    );
    expect(notice.textContent).toContain('Delete photos you no longer need to make room.');
    expect(view.names()[0]).toBe('small.jpg');
    expect(view.pills()[0]).toBe('Checking');
  });

  it('refuses a photo with more pixels than a photo may have, before sending it', async () => {
    const view = await open(LIBRARY);
    PHOTO_PIXELS.read = () => Promise.resolve({ width: 9000, height: 6000 });

    await view.pick([file('huge.jpg', 2 * MiB)]);

    expect(view.media.uploadCalls.made).toEqual([]);
    expect(view.main().textContent).toContain("huge.jpg: it's too large to use");
  });

  it("waits out the server's own limit on uploads at once, never as the blogger's fault", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const view = await open(LIBRARY, {
        prepare: (media) =>
          media.uploadCalls.answer(
            refused(
              429,
              'too-many-requests',
              'We’re busy just now. Please try again in a moment.',
              { retryAfter: 2 },
            ),
          ),
      });
      await view.pick([file('pie.jpg', MiB)]);
      const item = view.main().querySelector('pp-uploader .item')!;
      expect(item.textContent).toContain('Waiting');
      expect(item.textContent).not.toContain('Not added');

      await vi.advanceTimersByTimeAsync(2100);
      await view.settle();
      expect(view.media.uploadCalls.made.length).toBe(2);
    } finally {
      vi.useRealTimers();
    }
  });

  it("saves a photo's words as they are typed, and its subject", async () => {
    const view = await open(LIBRARY);
    await view.openPhoto('pie.jpg');
    const drawer = view.drawer()!;
    expect(drawer.querySelector('h2')?.textContent?.trim()).toBe('pie.jpg');

    const caption = [...drawer.querySelectorAll('pp-field')]
      .find((f) => f.textContent?.includes('Caption'))!
      .querySelector('textarea')!;
    caption.value = 'Best the day it is made.';
    caption.dispatchEvent(new Event('input'));
    await view.settle();

    expect(view.media.updateCalls.made.at(-1)?.slice(0, 3)).toEqual([
      'apple-pie',
      PIE.id,
      {
        version: '1',
        altText: 'A pie cooling on a rack',
        caption: 'Best the day it is made.',
        credit: null,
        focalX: 500,
        focalY: 500,
      },
    ]);

    const across = drawer.querySelector<HTMLInputElement>('input[type="range"]')!;
    expect(across.getAttribute('aria-valuetext')).toBe('50% from the left');
    across.value = '33';
    across.dispatchEvent(new Event('input'));
    await view.settle();
    expect((view.media.updateCalls.made.at(-1)?.[2] as MediaPhotoChange).focalX).toBe(330);
    expect((view.media.updateCalls.made.at(-1)?.[2] as MediaPhotoChange).version).toBe('2');
  });

  it('never saves over words changed elsewhere unasked', async () => {
    const view = await open(LIBRARY, {
      prepare: (media) =>
        media.updateCalls.answer(
          refused(409, 'photo-changed', 'This photo was changed just now, maybe in another tab.'),
        ),
    });
    await view.openPhoto('pie.jpg');
    const drawer = view.drawer()!;
    const alt = drawer.querySelector('textarea')!;
    alt.value = 'Mine';
    alt.dispatchEvent(new Event('input'));
    await view.settle();

    expect(drawer.textContent).toContain('This photo was changed somewhere else');
    expect(view.media.updateCalls.made.length).toBe(1);
    view.buttonIn(drawer, 'Keep my words').click();
    await view.settle();
    expect((view.media.updateCalls.made.at(-1)?.[2] as MediaPhotoChange).altText).toBe('Mine');
  });

  it("shows an Author another's photo read-only, and their own to change and delete", async () => {
    const view = await open(LIBRARY, { role: 'author' });
    await view.openPhoto('tart.heic');
    let drawer = view.drawer()!;
    expect(drawer.textContent).toContain(
      'Only an editor or owner can change a photo someone else uploaded.',
    );
    expect(drawer.querySelector('textarea')?.readOnly).toBe(true);
    expect(() => view.buttonIn(drawer, 'Delete photo')).toThrow();
    view.buttonIn(drawer, 'Done').click();
    await view.settle();

    await view.openPhoto('pie.jpg');
    drawer = view.drawer()!;
    expect(drawer.querySelector('textarea')?.readOnly).toBe(false);
    expect(view.buttonIn(drawer, 'Delete photo')).toBeTruthy();
  });

  it('says where a photo is still used, and deletes one that is not', async () => {
    const view = await open(LIBRARY, {
      prepare: (media) =>
        media.deleteCalls.answer(
          refused(409, 'photo-in-use', 'This photo is still used on your blog.', {
            extensions: {
              uses: [
                {
                  kind: 'post',
                  id: POST,
                  title: 'Apple pie',
                  inTrash: false,
                  places: ['featured-image', 'body'],
                },
                { kind: 'post', id: null, title: null, inTrash: true, places: ['body'] },
              ],
            },
          }),
        ),
    });
    await view.openPhoto('pie.jpg');
    view.buttonIn(view.drawer()!, 'Delete photo').click();
    await view.settle();
    let confirm = document.querySelector<HTMLDialogElement>(
      'ppa-photo-details pp-dialog dialog[open]',
    )!;
    expect(confirm.textContent).toContain("It's deleted for good");
    view.buttonIn(confirm, 'Delete photo').click();
    await view.settle();

    confirm = document.querySelector<HTMLDialogElement>(
      'ppa-photo-details pp-dialog dialog[open]',
    )!;
    expect(confirm.textContent).toContain('This photo is still used');
    const link = confirm.querySelector('a')!;
    expect(link.textContent?.trim()).toBe('Apple pie');
    expect(link.getAttribute('href')).toBe(`/dashboard/sites/apple-pie/posts/${POST}`);
    expect(confirm.textContent).toContain('featured image and in the post');
    expect(confirm.textContent).toContain("A post you can't open");
    expect(confirm.textContent).toContain('(in the trash)');
    // The button pressed has gone: focus is on the one that took its place.
    expect(document.activeElement).toBe(view.buttonIn(confirm, 'OK'));
    view.buttonIn(confirm, 'OK').click();
    await view.settle();

    view.buttonIn(view.drawer()!, 'Delete photo').click();
    await view.settle();
    confirm = document.querySelector<HTMLDialogElement>(
      'ppa-photo-details pp-dialog dialog[open]',
    )!;
    view.buttonIn(confirm, 'Delete photo').click();
    await view.settle();
    expect(view.names()).toEqual(['tart.heic']);
    expect(view.toasts.at(-1)?.message).toBe('“pie.jpg” was deleted.');
    // Its card is gone, and so is the drawer: focus waits on the list.
    expect(document.activeElement?.tagName).toBe('PP-LIST');
    expect(view.media.storageCalls.made.length).toBeGreaterThan(1);
  });

  it('asks before leaving while photos are still being added, and stays by default', async () => {
    const view = await open(LIBRARY, {
      prepare: (media) => {
        media.uploadCalls.answer = () => undefined;
        media.upload = () => new Promise<ApiResult<MediaUploaded>>(() => undefined);
      },
    });
    await view.pick([file('pie.jpg', MiB)]);
    const going = TestBed.inject(Router).navigateByUrl('/dashboard/sites/apple-pie/posts');
    // The navigation waits on the question, so the page is never stable: a few turns let the question draw.
    for (let i = 0; i < 5; i += 1) {
      await new Promise((resolve) => setTimeout(resolve, 10));
    }

    const question = [...document.querySelectorAll<HTMLDialogElement>('dialog[open]')].find((d) =>
      d.textContent?.includes('Leave Photos?'),
    )!;
    expect(question.textContent).toContain('Photos are still being added.');
    view.buttonIn(question, 'Stay on this page').click();
    expect(await going).toBe(false);
    await view.settle();
    expect(view.url()).toBe(LIBRARY);
  });

  it('has no accessibility violations, with a photo open too', async () => {
    const view = await open(LIBRARY, {
      prepare: (media) =>
        media.listCalls.answer(ok({ items: [PIE, CHECKING, UNSAFE], nextCursor: null })),
    });
    const rules = { 'color-contrast': { enabled: false } };
    expect((await axe.run(view.main(), { rules })).violations).toEqual([]);
    await view.openPhoto('pie.jpg');
    expect((await axe.run(view.drawer()!, { rules })).violations).toEqual([]);
  });
});
