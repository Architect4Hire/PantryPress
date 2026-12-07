import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  Injector,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { Title } from '@angular/platform-browser';
import { ActivatedRoute, ParamMap, Router } from '@angular/router';
import {
  PpButton,
  PpDialog,
  PpEmptyState,
  PpField,
  PpList,
  PpListStatus,
  PpNotice,
  PpPageHeader,
  PpPageTurn,
  PpProgress,
  PpSelect,
  PpStatusPill,
  PpSwitch,
  PpToaster,
  PpUploader,
} from '@pantrypress/ui';
import type { ApiProblem } from '../../core/api/api-problem';
import {
  MEDIA_LIMITS,
  MediaClient,
  type MediaPhoto,
  type MediaStatus,
  type MediaStorageUsage,
  type MediaUploaded,
} from '../../core/media/media-client';
import { SessionClient } from '../../core/session/session-client';
import { signInFor } from '../../core/session/session-guards';
import { DashboardSites } from '../dashboard/dashboard-sites';
import { browserPixels, checkPhotos, type PhotoRefusal, type PixelReader } from './photo-checks';
import { PhotoDetails } from './photo-details';
import { PhotoUploads } from './photo-uploads';
import { photoState, roomLeft, storageInWords, type PhotoState } from './photo-words';

/** How many photos one page shows. */
export const PHOTO_PAGE = 24;

/** How often the screen looks again at photos still being checked or prepared. */
export const WATCH_EVERY_MS = 5000;

/** The pixel reader the screen uses; a test gives its own. */
export const PHOTO_PIXELS = { read: browserPixels as PixelReader };

/** What the address asks the list for (`?status=&mine=true`). Anything else in it is ignored. */
export interface PhotoFilters {
  readonly status: MediaStatus | '';
  readonly mine: boolean;
}

const STATUS_CHOICES: readonly { readonly value: MediaStatus | ''; readonly label: string }[] = [
  { value: '', label: 'All photos' },
  { value: 'ready', label: 'Ready' },
  { value: 'staged', label: 'Not checked yet' },
  { value: 'accepted', label: 'Not prepared yet' },
  { value: 'rejected', label: 'Refused' },
];

export function readPhotoFilters(params: ParamMap): PhotoFilters {
  const status = params.get('status') ?? '';
  return {
    status: STATUS_CHOICES.some((choice) => choice.value === status)
      ? (status as MediaStatus | '')
      : '',
    mine: params.get('mine') === 'true',
  };
}

type Storage =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly usage: MediaStorageUsage }
  | { readonly kind: 'failed' };

/**
 * A site's photo library (PP6.9; MED-001 to MED-005): uploading photos, how much storage they take, and every photo of the
 * site, newest first, a page at a time, with where each stands.
 *
 * - The one primary action is Upload photos. Picked photos are checked first as far as the browser can tell - their type
 *   and size, whether they fit in the storage left, and their pixels - and only those that pass are sent, two at a time,
 *   each with its progress; the server checks everything again.
 * - Storage reads "1.2 GB of 2 GB used", never naming a plan. Past the limit, every photo still works and only new uploads
 *   are refused, and deleting photos is the way on.
 * - A photo being checked or prepared is looked at again every few seconds until it settles; one stuck too long is shown
 *   as not checked or not prepared, with uploading it again as the way on.
 * - Choosing a photo opens its details: its words and subject, which save themselves, and Delete.
 * - The address holds the filters (`?status=ready&mine=true`), so Back and a reload keep them.
 */
@Component({
  selector: 'ppa-photo-library',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PhotoDetails,
    PpButton,
    PpDialog,
    PpEmptyState,
    PpField,
    PpList,
    PpNotice,
    PpPageHeader,
    PpProgress,
    PpSelect,
    PpStatusPill,
    PpSwitch,
    PpUploader,
  ],
  providers: [PhotoUploads],
  templateUrl: './photo-library.html',
  styleUrl: './photo-library.css',
})
export class PhotoLibrary {
  private readonly media = inject(MediaClient);
  private readonly sites = inject(DashboardSites);
  private readonly sessions = inject(SessionClient);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly toaster = inject(PpToaster);
  private readonly injector = inject(Injector);
  private readonly listRegion = viewChild(PpList, { read: ElementRef });
  protected readonly details = viewChild(PhotoDetails);
  protected readonly uploads = inject(PhotoUploads);

  protected readonly statusChoices = STATUS_CHOICES;
  protected readonly limits = MEDIA_LIMITS;
  protected readonly accept =
    'image/jpeg,image/png,image/webp,image/heic,image/heif,.jpg,.jpeg,.png,.webp,.heic,.heif';

  protected readonly site = computed(() => {
    const current = this.sites.current();
    return current.kind === 'ready' ? current.site : null;
  });

  protected readonly filters = signal<PhotoFilters>(
    readPhotoFilters(this.route.snapshot.queryParamMap),
  );
  protected readonly status = signal<PpListStatus>('loading');
  protected readonly items = signal<readonly MediaPhoto[]>([]);
  protected readonly nextCursor = signal<string | null>(null);
  private readonly cursors = signal<readonly (string | null)[]>([null]);
  protected readonly page = computed(() => this.cursors().length);
  protected readonly storage = signal<Storage>({ kind: 'loading' });
  protected readonly refused = signal<readonly PhotoRefusal[]>([]);
  protected readonly refusedForRoom = signal(false);
  /** Ready photos whose picture could not be had, by id, with how many times it was asked for. */
  protected readonly missing = signal<ReadonlyMap<string, number>>(new Map());
  protected readonly now = signal(Date.now());
  protected readonly chosen = signal<string | null>(null);
  protected readonly detailsOpen = signal(false);
  private readonly quiet = signal(false);

  protected readonly narrowed = computed(() => this.filters().status !== '' || this.filters().mine);
  protected readonly chosenPhoto = computed(
    () => this.items().find((photo) => photo.id === this.chosen()) ?? null,
  );
  protected readonly chosenMissing = computed(() => {
    const id = this.chosen();
    return id !== null && this.missing().has(id);
  });
  protected readonly storageWords = computed(() => {
    const storage = this.storage();
    return storage.kind === 'ready' ? storageInWords(storage.usage) : null;
  });
  protected readonly storagePercent = computed(() => {
    const storage = this.storage();
    if (storage.kind !== 'ready' || storage.usage.limitBytes === 0) {
      return 0;
    }
    return Math.min(100, Math.round((storage.usage.usedBytes / storage.usage.limitBytes) * 100));
  });
  protected readonly overLimit = computed(() => {
    const storage = this.storage();
    return storage.kind === 'ready' && storage.usage.usedBytes >= storage.usage.limitBytes;
  });
  protected readonly resultsText = computed(() => {
    if (this.status() !== 'ready' || this.quiet()) {
      return undefined;
    }
    const count = this.items().length;
    if (count === 0) {
      return this.narrowed() ? 'No photos match' : 'No photos';
    }
    const words = `${count} ${count === 1 ? 'photo' : 'photos'}`;
    return this.page() > 1 ? `Page ${this.page()}, ${words}` : words;
  });

  protected readonly leaving = signal(false);
  protected readonly leaveWords = signal('');
  private answerLeave: ((leave: boolean) => void) | null = null;
  private focusListOnClose = false;
  private asked = 0;
  private watcher: ReturnType<typeof setInterval> | null = null;

  constructor() {
    const title = inject(Title);
    effect(() => {
      const site = this.site();
      title.setTitle(site ? `Photos - ${site.name} - PantryPress` : 'Photos - PantryPress');
      if (site !== null) {
        untracked(() =>
          this.uploads.start(site.slug, {
            added: (photo) => void this.added(photo),
            signedOut: (problem) => void this.signedOut(problem),
          }),
        );
      }
    });

    const subscription = this.route.queryParamMap.subscribe((params) => {
      const next = readPhotoFilters(params);
      const now = untracked(this.filters);
      const changed = next.status !== now.status || next.mine !== now.mine;
      this.filters.set(next);
      if (changed || untracked(this.status) === 'loading') {
        void this.load([null]);
      }
    });
    void this.loadStorage();

    this.watcher = setInterval(() => void this.watch(), WATCH_EVERY_MS);
    // A reload or a closed tab with photos still being sent: the browser's own question.
    const view = inject(DOCUMENT).defaultView;
    const unload = (event: BeforeUnloadEvent) => {
      if (untracked(this.uploads.busy)) {
        event.preventDefault();
      }
    };
    view?.addEventListener('beforeunload', unload);
    inject(DestroyRef).onDestroy(() => {
      view?.removeEventListener('beforeunload', unload);
      this.answerLeave?.(true);
      subscription.unsubscribe();
      if (this.watcher !== null) {
        clearInterval(this.watcher);
      }
    });
  }

  protected stateOf(photo: MediaPhoto): PhotoState {
    return photoState(photo, this.now(), this.missing().has(photo.id));
  }

  protected previewOf(photo: MediaPhoto): string | null {
    const slug = this.slug();
    return slug !== null && photo.status === 'ready' && !this.missing().has(photo.id)
      ? this.media.previewUrl(slug, photo.id)
      : null;
  }

  /** An Owner or Editor changes any photo; an Author only their own uploads (SITE-010). The server decides again. */
  protected canChange(photo: MediaPhoto | null): boolean {
    const site = this.site();
    if (photo === null || site === null) {
      return false;
    }
    return (
      site.role !== 'author' ||
      (photo.uploaderId !== null && photo.uploaderId === this.sessions.session()?.accountId)
    );
  }

  protected openPhoto(photo: MediaPhoto): void {
    this.chosen.set(photo.id);
    this.detailsOpen.set(true);
  }

  protected pictureFailed(id: string): void {
    this.missing.update((missing) => new Map(missing).set(id, (missing.get(id) ?? 0) + 1));
  }

  protected async picked(files: File[]): Promise<void> {
    const storage = this.storage();
    const room =
      storage.kind === 'ready' ? roomLeft(storage.usage) - this.uploads.pendingBytes() : null;
    const checks = await checkPhotos(
      files,
      room === null ? null : Math.max(0, room),
      PHOTO_PIXELS.read,
    );
    this.refused.set(checks.refused);
    this.refusedForRoom.set(checks.full);
    if (checks.refused.length > 0) {
      this.toaster.announce(
        `${checks.refused.length === 1 ? '1 photo' : `${checks.refused.length} photos`} won't be uploaded. The reasons are listed above the photos.`,
      );
    }
    if (checks.accepted.length > 0) {
      this.uploads.add(checks.accepted);
    }
  }

  protected dismissRefused(): void {
    this.refused.set([]);
    this.refusedForRoom.set(false);
  }

  protected chooseStatus(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    void this.navigate({ status: value === '' ? null : value });
  }

  protected chooseMine(mine: boolean): void {
    void this.navigate({ mine: mine ? 'true' : null });
  }

  protected clear(): void {
    this.listRegion()?.nativeElement.focus();
    void this.navigate({ status: null, mine: null });
  }

  protected turn(turn: PpPageTurn): void {
    const cursors = this.cursors();
    if (turn === 'next') {
      const next = this.nextCursor();
      if (next !== null) {
        void this.load([...cursors, next]);
      }
    } else if (cursors.length > 1) {
      void this.load(cursors.slice(0, -1));
    }
  }

  protected reload(): void {
    void this.load(this.cursors());
  }

  protected retryStorage(): void {
    void this.loadStorage();
  }

  /** The details saved the photo's words: the list shows them. */
  protected photoChanged(photo: MediaPhoto): void {
    this.items.update((items) => items.map((item) => (item.id === photo.id ? photo : item)));
  }

  /** The photo is gone: off the list, and its room back. */
  protected photoDeleted(id: string): void {
    this.items.update((items) => items.filter((item) => item.id !== id));
    this.chosen.set(null);
    // The photo's card has gone, and the drawer closes on the next render: focus waits on the list once it has.
    this.focusListOnClose = true;
    void this.loadStorage();
  }

  /** The drawer closed: after a delete, focus goes to the list, never to a card that is no longer there. */
  protected detailsClosed(open: boolean): void {
    this.detailsOpen.set(open);
    if (!open && this.focusListOnClose) {
      this.focusListOnClose = false;
      // After the drawer and its question have closed and given focus back - to a card that is gone.
      afterNextRender(() => setTimeout(() => this.listRegion()?.nativeElement.focus()), {
        injector: this.injector,
      });
    }
  }

  /**
   * The leave guard's question (PP6.9): photos still being sent stop if the screen is left, and words not yet saved are
   * kept on this device but not with the server. Staying is the default answer.
   */
  async canLeave(): Promise<boolean> {
    const sending = this.uploads.busy();
    const unsaved = this.details()?.hasUnsaved() ?? false;
    if (!sending && !unsaved) {
      return true;
    }
    this.leaveWords.set(
      sending
        ? 'Photos are still being added. If you leave now, the ones not added yet are stopped, and you can upload them again later.'
        : "This photo's latest words aren't saved yet. They're kept on this device and saved when you open the photo again.",
    );
    this.leaving.set(true);
    return new Promise((resolve) => (this.answerLeave = resolve));
  }

  protected answer(leave: boolean): void {
    this.leaving.set(false);
    const answer = this.answerLeave;
    this.answerLeave = null;
    answer?.(leave);
  }

  protected leaveClosed(open: boolean): void {
    if (!open && this.answerLeave !== null) {
      this.answer(false);
    }
  }

  private async added(uploaded: MediaUploaded): Promise<void> {
    void this.loadStorage();
    const slug = this.slug();
    const filters = this.filters();
    // Shown at the top of the first page, where the server will list it, when the list in view would hold it.
    if (
      slug === null ||
      this.page() !== 1 ||
      (filters.status !== '' && filters.status !== uploaded.status)
    ) {
      return;
    }
    const result = await this.media.get(slug, uploaded.id);
    if (result.ok && !this.items().some((item) => item.id === uploaded.id)) {
      this.items.update((items) => [result.value, ...items]);
      if (untracked(this.status) !== 'loading') {
        this.status.set('ready');
      }
    }
  }

  /**
   * Looks again at the photos on this page that are still being checked or prepared, one read each, until each settles;
   * and asks again for a ready photo's picture that was not there yet.
   */
  private async watch(): Promise<void> {
    this.now.set(Date.now());
    const slug = this.slug();
    if (slug === null || this.status() !== 'ready') {
      return;
    }
    const waiting = this.items()
      .filter((photo) => this.stateOf(photo).waiting)
      .slice(0, 8);
    // A picture still being made is asked for again: dropping the mark draws its image anew.
    const retry = waiting.filter((photo) => photo.status === 'ready').map((photo) => photo.id);
    if (retry.length > 0) {
      this.missing.update((missing) => {
        const next = new Map(missing);
        retry.forEach((id) => next.delete(id));
        return next;
      });
    }
    for (const photo of waiting.filter((p) => p.status !== 'ready')) {
      const result = await this.media.get(slug, photo.id);
      if (result.ok) {
        if (result.value.status !== photo.status || result.value.problem !== photo.problem) {
          this.photoChanged(result.value);
          if (result.value.status === 'ready') {
            this.toaster.announce(`${result.value.fileName} is ready to use.`);
          }
        }
      } else if (result.problem.status === 404) {
        this.items.update((items) => items.filter((item) => item.id !== photo.id));
      } else if (await this.signedOut(result.problem)) {
        return;
      }
    }
  }

  private async loadStorage(): Promise<void> {
    const slug = this.slug();
    if (slug === null) {
      return;
    }
    const result = await this.media.storage(slug);
    if (result.ok) {
      this.storage.set({ kind: 'ready', usage: result.value });
    } else if (!(await this.signedOut(result.problem))) {
      // The screen still works without it: the server checks room at upload.
      this.storage.set({ kind: 'failed' });
    }
  }

  private async load(cursors: readonly (string | null)[], quiet = false): Promise<void> {
    const slug = this.slug();
    if (slug === null) {
      return;
    }
    const ask = ++this.asked;
    this.quiet.set(quiet);
    const filters = this.filters();
    const cursor = cursors[cursors.length - 1];
    this.status.set('loading');
    const result = await this.media.list(slug, {
      limit: PHOTO_PAGE,
      ...(cursor === null ? {} : { cursor }),
      ...(filters.status === '' ? {} : { status: filters.status }),
      mine: filters.mine,
    });
    if (ask !== this.asked) {
      return;
    }
    if (result.ok) {
      if (result.value.items.length === 0 && cursors.length > 1) {
        await this.load(cursors.slice(0, -1), quiet);
        return;
      }
      this.items.set(result.value.items);
      this.nextCursor.set(result.value.nextCursor);
      this.cursors.set(cursors);
      this.status.set('ready');
    } else if (result.problem.status === 400 && cursor !== null) {
      // A cursor the list no longer takes: start again from the first page.
      await this.load([null]);
    } else if (!(await this.signedOut(result.problem))) {
      this.status.set('error');
    }
  }

  private navigate(changes: Record<string, string | null>): Promise<boolean> {
    return this.router.navigate([], {
      relativeTo: this.route,
      queryParams: changes,
      queryParamsHandling: 'merge',
    });
  }

  protected slug(): string | null {
    return this.site()?.slug ?? null;
  }

  private async signedOut(problem: ApiProblem): Promise<boolean> {
    if (problem.status !== 401) {
      return false;
    }
    await this.router.navigateByUrl(signInFor(this.router, this.router.url, problem));
    return true;
  }
}
