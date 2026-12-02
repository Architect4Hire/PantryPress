import { computed, signal } from '@angular/core';
import type { PpSaveState } from '@pantrypress/ui';
import { type ApiProblem, type ApiResult, UNEXPECTED_CODE } from '../../core/api/api-problem';
import type { OutstandingPostSave, PostDraft, PostDrafts } from '../../core/posts/post-drafts';
import {
  POST_CHANGED_CODE,
  POST_DELETED_CODE,
  POST_NOT_FOUND_CODE,
  POST_SLUG_TAKEN_CODE,
  type PostDetail,
  type PostPutBackAddress,
  type PostRevisionRestored,
  type PostsClient,
} from '../../core/posts/posts-client';
import {
  changedFields,
  contentOf,
  differsFrom,
  EMPTY_FIELDS,
  fieldsFrom,
  fieldsOf,
  imagesOf,
  NO_IMAGES,
  placeErrors,
  type PlacedErrors,
  type PostField,
  type PostFields,
  restoreFields,
  withFields,
} from './post-form';

/** How long a pause in typing is before it is saved: inside PNFR-007's two seconds. */
export const SAVE_DELAY_MS = 1500;

/** How long to wait before sending a save that did not get through again, then again; the last repeats. */
export const RETRY_DELAYS_MS = [2000, 4000, 8000, 15000, 30000] as const;

/** A save kept here this long may have landed beyond the server's memory of its key (24 hours, PP1.9). */
export const STALE_SAVE_MS = 23 * 60 * 60 * 1000;

export const KEPT_HERE = 'Your changes are kept on this device.';
export const FIX_MARKED = "Fix what's marked below.";
export const NEEDS_TITLE = 'Give the post a title.';
export const RESTORE_TAKEN =
  "Another post now uses this post's web address. Put this one back at a nearby address instead, or change that post's " +
  'address and try again.';
export const STALE_SAVE =
  "We couldn't confirm your last save. If this post is already in your list, open it there instead.";

/** How long putting a version back waits for a save on its way before it says it could not. */
export const SETTLE_WAIT_MS = 5000;

/**
 * What putting a version back ended with (PP5.12):
 * - `restored`: the post now holds the version's words, and saving carries on from the answer;
 * - `unsaved`: an edit here could not be saved first, so nothing was put back - still on its way, or refused until the
 *   person fixes it (`needsFixing`);
 * - `changed`: the post was changed somewhere else, so nothing was put back, and the newest copy is on screen now;
 * - `stopped`: saving has stopped (the trash, a post no longer here, or a conflict the person decides), and the screen
 *   says why;
 * - `landed`: the server did it, but its answer could not be read; the post was read again and is shown as it now stands;
 * - `failed`: no final answer - the same request, with the same key, may be sent again (`again`) - or a refusal.
 */
export type VersionRestore =
  | { readonly kind: 'restored'; readonly restored: PostRevisionRestored }
  | { readonly kind: 'unsaved'; readonly needsFixing: boolean }
  | { readonly kind: 'changed' }
  | { readonly kind: 'stopped' }
  | { readonly kind: 'landed' }
  | { readonly kind: 'failed'; readonly problem: ApiProblem; readonly again: boolean };

/** What a versioned action on the post ended with (`PostAutosave.act`): as `VersionRestore`, with the answer when `done`. */
export type PostAction<T> =
  | { readonly kind: 'done'; readonly value: T }
  | Exclude<VersionRestore, { readonly kind: 'restored' }>;

/** A refusal saving itself stops on: the post is in the trash, or is not on this site any more. */
function stopsSaving(problem: ApiProblem): boolean {
  return (
    problem.status === 401 ||
    problem.code === POST_DELETED_CODE ||
    problem.code === POST_NOT_FOUND_CODE ||
    problem.code === 'not-found' ||
    problem.code === 'site-not-found'
  );
}

/**
 * Why saving has stopped until the person decides: the post changed somewhere else (`changed`), it is in the trash
 * (`deleted`), or there is no such post on this site any more (`gone`).
 */
export type PostSaveStop = 'changed' | 'deleted' | 'gone';

/** What the screen shows of saving. `none` shows nothing: a new post with no title yet. */
export type PostSaveView =
  { readonly state: 'none' } | { readonly state: PpSaveState; readonly detail?: string };

export interface PostAutosaveDeps {
  readonly posts: Pick<PostsClient, 'get' | 'create' | 'update' | 'restore' | 'restoreRevision'>;
  readonly drafts: Pick<PostDrafts, 'read' | 'write' | 'remove'>;
  readonly newKey: () => string;
  /** The session ended: keep everything here and go and sign in. */
  readonly signedOut: (problem: ApiProblem) => void;
  /** The new post now exists: give the screen its address. */
  readonly created: (post: PostDetail) => void;
  /** Now, as milliseconds; a test moves it. */
  readonly now?: () => number;
}

/**
 * The post editor's autosave (POST-003, PNFR-007), the recipe editor's shape (frontend.md, "Autosave"): every pause is
 * saved within two seconds, and nothing typed is lost to a reload or a lost connection.
 *
 * - Every edit is written to this device at once (`PostDrafts`) and cleared only once the server has it.
 * - One save is in flight at a time; what is typed meanwhile goes in the next.
 * - A save sent and never answered may have landed, so it is sent again exactly - key, version, and post - before
 *   anything newer, and survives a reload in the draft.
 * - A post changed somewhere else is never overwritten unasked: saving stops, and the person keeps their edits over the
 *   newer copy (`keepMine`) or takes the newer copy (`useSaved`).
 * - A new post is made by its first save with a title, under a key kept in its draft, so a reload before the answer
 *   makes the same post rather than a second.
 */
export class PostAutosave {
  private readonly fieldsState = signal<PostFields>(EMPTY_FIELDS);
  private readonly baseState = signal<PostDetail | null>(null);
  private readonly stopState = signal<PostSaveStop | null>(null);
  private readonly localErrors = signal<Partial<Record<PostField, string>>>({});
  private readonly serverErrors = signal<PlacedErrors>({ slots: {}, elsewhere: [] });
  private readonly refusalState = signal<string | null>(null);
  private readonly inFlight = signal(false);
  private readonly waiting = signal(false);
  private readonly retrying = signal(false);
  private readonly outstandingState = signal<OutstandingPostSave | null>(null);

  private edited = new Set<PostField>();
  private timer: ReturnType<typeof setTimeout> | null = null;
  private attempts = 0;
  private again = false;
  private closed = false;
  /** A versioned action, or a read of the newest copy, is on its way: no save goes until it is answered for. */
  private acting = false;
  /** The last of them: each waits for the one before, so an older answer never lands over a newer one. */
  private turn: Promise<unknown> = Promise.resolve();

  readonly fields = this.fieldsState.asReadonly();
  readonly base = this.baseState.asReadonly();
  readonly stop = this.stopState.asReadonly();
  readonly refusal = this.refusalState.asReadonly();
  readonly errors = computed<PlacedErrors>(() => ({
    slots: { ...this.serverErrors().slots, ...this.localErrors() },
    elsewhere: this.serverErrors().elsewhere,
  }));

  /** Whether there are edits here the server does not have. */
  readonly hasEdits = computed(() => {
    const base = this.baseState();
    return (
      this.outstandingState() !== null ||
      (base === null
        ? changedFields(this.fieldsState(), EMPTY_FIELDS).length > 0
        : differsFrom(this.fieldsState(), base))
    );
  });

  /** Whether a save is on its way or waiting to be sent again. */
  readonly busy = computed(() => this.inFlight() || this.retrying());

  readonly view = computed<PostSaveView>(() => {
    if (this.stopState() !== null) {
      return this.hasEdits() ? { state: 'failed', detail: KEPT_HERE } : { state: 'none' };
    }
    const base = this.baseState();
    if (this.inFlight()) {
      return { state: 'saving' };
    }
    if (this.retrying()) {
      return { state: 'retrying', detail: KEPT_HERE };
    }
    const errors = this.errors();
    if (
      this.refusalState() !== null ||
      Object.keys(errors.slots).length > 0 ||
      errors.elsewhere.length > 0
    ) {
      return { state: 'failed', detail: FIX_MARKED };
    }
    if (
      base === null &&
      this.outstandingState() === null &&
      this.fieldsState().title.trim() === ''
    ) {
      return { state: 'none' };
    }
    if (this.waiting() || base === null || differsFrom(this.fieldsState(), base)) {
      return { state: 'pending' };
    }
    return { state: 'saved' };
  });

  constructor(
    private readonly deps: PostAutosaveDeps,
    private readonly account: string,
    private readonly slug: string,
  ) {}

  private now(): number {
    return this.deps.now?.() ?? Date.now();
  }

  /** Starts on a new post: a draft started here before is picked up where it was left (and says so: true). */
  startNew(): boolean {
    const draft = this.deps.drafts.read(this.account, this.slug, null);
    // A post not made yet has no byline of its own: a draft without one is nobody, and the save settles it.
    const fields = draft === null ? null : restoreFields(draft.fields, '');
    if (draft === null || fields === null) {
      return false;
    }
    this.fieldsState.set(fields);
    this.edited = new Set(fieldsOf(draft.edited));
    this.outstandingState.set(this.fresh(draft.outstanding));
    this.schedule(0);
    return true;
  }

  /**
   * Starts on a post the server answered for. Edits kept on this device are put back: sent at once when they were made
   * on this very version (or a save of them is still waiting), and otherwise held while the person decides. Says
   * whether there were any.
   */
  startWith(post: PostDetail): boolean {
    this.baseState.set(post);
    this.fieldsState.set(fieldsFrom(post));
    const draft = this.deps.drafts.read(this.account, this.slug, post.id);
    const fields =
      draft === null ? null : restoreFields(draft.fields, post.authorId ?? '', imagesOf(post));
    if (draft === null || fields === null) {
      if (post.deletedAt !== null) {
        this.stopState.set('deleted');
      }
      return false;
    }
    this.fieldsState.set(fields);
    this.edited = new Set(fieldsOf(draft.edited));
    this.outstandingState.set(this.fresh(draft.outstanding));
    if (post.deletedAt !== null && this.outstandingState() === null) {
      this.stopState.set('deleted');
    } else if (this.outstandingState() === null && draft.baseVersion !== post.version) {
      this.stopState.set('changed');
    } else {
      this.schedule(0);
    }
    return true;
  }

  /** The person changed the form. */
  edit(fields: PostFields): void {
    for (const field of changedFields(this.fieldsState(), fields)) {
      this.edited.add(field);
    }
    this.fieldsState.set(fields);
    this.keep();
    if (this.stopState() === null) {
      this.schedule(SAVE_DELAY_MS);
    }
  }

  /** Saves now whatever is waiting: leaving the screen, or the connection is back. */
  saveNow(): void {
    if (this.stopState() === null && (this.timer !== null || this.retrying() || this.again)) {
      this.schedule(0);
    }
  }

  online(): void {
    if (this.retrying()) {
      this.schedule(0);
    }
  }

  /** Keeps the person's edits over the newest copy of the post, and saves them. */
  async keepMine(): Promise<void> {
    const latest = await this.reread();
    if (latest === null) {
      return;
    }
    this.stopState.set(null);
    this.fieldsState.set(withFields(fieldsFrom(latest), this.fieldsState(), this.edited));
    this.keep();
    this.schedule(0);
  }

  /** Gives up the edits made here and shows the newest copy. Answers what was let go, for an undo. */
  async useSaved(): Promise<PostDraft | null> {
    const kept = this.snapshot();
    const latest = await this.reread();
    if (latest === null) {
      return null;
    }
    this.stopState.set(null);
    this.fieldsState.set(fieldsFrom(latest));
    this.edited.clear();
    this.outstandingState.set(null);
    this.localErrors.set({});
    this.serverErrors.set({ slots: {}, elsewhere: [] });
    this.deps.drafts.remove(this.account, this.slug, latest.id);
    return kept;
  }

  /** Puts back what `useSaved` let go: its undo. */
  bringBack(kept: PostDraft): void {
    const base = this.baseState();
    const fields = restoreFields(
      kept.fields,
      base?.authorId ?? '',
      base === null ? NO_IMAGES : imagesOf(base),
    );
    if (fields === null) {
      return;
    }
    this.fieldsState.set(fields);
    this.edited = new Set(fieldsOf(kept.edited));
    this.outstandingState.set(this.fresh(kept.outstanding));
    this.keep();
    // The newer copy is on screen: the choice between it and these edits is the person's again.
    this.stopState.set(this.baseState() === null ? null : 'changed');
    if (this.baseState() === null) {
      this.schedule(0);
    }
  }

  /**
   * The post has just been put in the trash from this screen (PP5.22), so saving stops as it would have on the next
   * save's own answer: nothing in the trash is edited. Anything typed here stays on this device, and `restore` saves it
   * over the post once it is back.
   */
  trashed(): void {
    if (this.baseState() === null) {
      return;
    }
    this.clearTimer();
    this.waiting.set(false);
    this.stopState.set('deleted');
  }

  /**
   * Puts the post back from the trash, then saves the edits kept here over it. With no `address` it goes back to its own,
   * which another post may have taken while it was in the trash (`RESTORE_TAKEN`, PP5.21); `{ derive: true }` has the
   * server settle a free one near it instead, and the post comes back at whatever address the answer holds.
   */
  async restore(address?: PostPutBackAddress): Promise<boolean> {
    const base = this.baseState();
    if (base === null) {
      return false;
    }
    const result = await this.deps.posts.restore(
      this.slug,
      base.id,
      this.deps.newKey(),
      ...(address === undefined ? [] : ([address] as const)),
    );
    if (!result.ok) {
      if (result.problem.code === POST_SLUG_TAKEN_CODE) {
        // Its own address is taken, and nothing in the trash is edited: the way on is another address (PP5.21).
        this.refusalState.set(RESTORE_TAKEN);
        return false;
      }
      this.refused(result.problem);
      return false;
    }
    await this.keepMine();
    return true;
  }

  /**
   * Sends whatever is waiting now and waits, up to `SETTLE_WAIT_MS`, for the server to have it. True when every edit
   * made here is saved and saving has not stopped: the moment a version can be put back without losing a word.
   */
  async settle(): Promise<boolean> {
    if (this.stopState() !== null) {
      return false;
    }
    this.saveNow();
    // The wall clock, as leaving's wait reads it: `now` is what a draft is dated by, and a test holds it still.
    const until = Date.now() + SETTLE_WAIT_MS;
    while (
      (this.waiting() || this.busy() || this.hasEdits()) &&
      this.stopState() === null &&
      this.view().state !== 'failed' &&
      Date.now() < until
    ) {
      await new Promise((resolve) => setTimeout(resolve, 50));
    }
    return this.stopState() === null && !this.waiting() && !this.busy() && !this.hasEdits();
  }

  /**
   * Puts a kept version's words back into the post (POST-003, PP5.12): first every edit here is saved, so the words it
   * replaces are the server's and are kept as a version of their own; then the post is restored at the version saving
   * last read, under the key `keyFor` gives that version - the same key for a retry of the same request, a new one when
   * the version moved. The answer's post becomes the one saving carries on from, so the next save is read by its
   * version; anything typed while the request was on its way is kept over it and saved next, never dropped.
   */
  async restoreVersion(
    revision: string,
    keyFor: (version: string) => string,
  ): Promise<VersionRestore> {
    const outcome = await this.act(keyFor, (post, key) =>
      this.deps.posts.restoreRevision(this.slug, post.id, revision, post.version, key),
    );
    return outcome.kind === 'done' ? { kind: 'restored', restored: outcome.value } : outcome;
  }

  /**
   * One versioned action on the post as last saved - putting a version back, publishing, scheduling, taking it down,
   * submitting, approving, or sending it back (PP5.12, PP5.14, PP5.16, PP5.17): first every edit here is saved, so the
   * action is taken on what the person sees; then `call` is made at the version saving last read, under the key `keyFor`
   * gives that version - the same key for a retry of the same request, a new one when the version moved. The answer's
   * post becomes the one saving carries on from; anything typed while the request was on its way is kept over it and
   * saved next, never dropped. A refusal other than the ones saving itself stops on is the caller's to word (`failed`).
   */
  act<T extends { readonly current: PostDetail }>(
    keyFor: (version: string) => string,
    call: (post: PostDetail, key: string) => Promise<ApiResult<T>>,
  ): Promise<PostAction<T>> {
    return this.inTurn(async () => {
      if (!(await this.settle())) {
        return this.stopState() === null
          ? { kind: 'unsaved', needsFixing: this.view().state === 'failed' }
          : { kind: 'stopped' };
      }
      const base = this.baseState();
      if (base === null) {
        return { kind: 'unsaved', needsFixing: false };
      }
      return this.held(() => this.answerTo(base, keyFor, call));
    });
  }

  /**
   * Reads the post again after someone else may have answered for it - a reviewer approved or sent it back, its time
   * came - and carries on from the newest copy. What is waiting is saved first; anything typed meanwhile is kept, and
   * over another person's words only once this person says so. True when the post was read and is the one shown.
   */
  refresh(): Promise<boolean> {
    return this.inTurn(async () => {
      if (!(await this.settle())) {
        return false;
      }
      const base = this.baseState();
      if (base === null) {
        return false;
      }
      return this.held(async () => {
        const sent = this.fieldsState();
        const latest = await this.deps.posts.get(this.slug, base.id);
        if (!latest.ok) {
          if (stopsSaving(latest.problem)) {
            this.refused(latest.problem);
          }
          return false;
        }
        return this.carryOn(latest.value, sent, base);
      });
    });
  }

  private async answerTo<T extends { readonly current: PostDetail }>(
    base: PostDetail,
    keyFor: (version: string) => string,
    call: (post: PostDetail, key: string) => Promise<ApiResult<T>>,
  ): Promise<PostAction<T>> {
    const sent = this.fieldsState();
    const result = await call(base, keyFor(base.version));
    if (result.ok) {
      this.carryOver(result.value.current, sent);
      return { kind: 'done', value: result.value };
    }
    const problem = result.problem;
    if (problem.status === 401) {
      this.deps.signedOut(problem);
      return { kind: 'failed', problem, again: false };
    }
    const unread =
      problem.code === UNEXPECTED_CODE && problem.status >= 200 && problem.status < 300;
    if (unread || problem.code === POST_CHANGED_CODE) {
      const latest = await this.deps.posts.get(this.slug, base.id);
      if (!latest.ok) {
        if (stopsSaving(latest.problem)) {
          this.refused(latest.problem);
          return { kind: 'stopped' };
        }
        // The newest copy could not be read: the same request, under the same key, finds out the same thing again.
        return { kind: 'failed', problem: latest.problem, again: true };
      }
      if (!this.carryOn(latest.value, sent, base)) {
        return { kind: 'stopped' };
      }
      return { kind: unread ? 'landed' : 'changed' };
    }
    if (stopsSaving(problem)) {
      this.refused(problem);
      return { kind: 'stopped' };
    }
    const again =
      problem.status === 0 ||
      problem.status >= 500 ||
      problem.status === 408 ||
      problem.status === 429 ||
      (problem.status === 409 && problem.code === 'idempotency-key-in-use');
    return { kind: 'failed', problem, again };
  }

  /** Carries on from an answer to this person's own request, with anything typed since it was sent kept over it. */
  private carryOver(post: PostDetail, sent: PostFields): void {
    const mine = this.fieldsState();
    const typed = changedFields(sent, mine);
    this.adopt(post);
    if (typed.length > 0) {
      this.edited = new Set(typed);
      this.fieldsState.set(withFields(this.fieldsState(), mine, this.edited));
      this.keep();
      if (this.closed) {
        this.again = true;
      } else {
        this.schedule(SAVE_DELAY_MS);
      }
    }
  }

  /**
   * Carries on from a copy of the post someone else may have moved. With nothing typed since `sent` it is simply shown.
   * Anything typed is kept over a copy whose words are the same - only its status moved - and otherwise saving stops
   * until the person chooses, since another person's words are never overwritten unasked. Says whether it carried on.
   */
  private carryOn(latest: PostDetail, sent: PostFields, base: PostDetail): boolean {
    if (latest.deletedAt !== null) {
      this.refused({ status: 409, code: POST_DELETED_CODE, title: '' });
      return false;
    }
    const typed = changedFields(sent, this.fieldsState());
    if (typed.length > 0 && changedFields(fieldsFrom(base), fieldsFrom(latest)).length > 0) {
      this.clearTimer();
      this.waiting.set(false);
      this.again = false;
      this.edited = new Set(typed);
      // Kept against the version it was typed on, so a reload asks the same question.
      this.keep();
      this.stopState.set('changed');
      return false;
    }
    this.carryOver(latest, sent);
    return true;
  }

  /** Runs what reads or moves the post one at a time. */
  private inTurn<R>(work: () => Promise<R>): Promise<R> {
    const next = this.turn.then(work, work);
    this.turn = next.catch(() => undefined);
    return next;
  }

  /** No save goes while this runs: one sent meanwhile would name a version the answer is about to move. */
  private async held<R>(work: () => Promise<R>): Promise<R> {
    this.acting = true;
    try {
      return await work();
    } finally {
      this.acting = false;
      if (this.again && this.stopState() === null) {
        if (this.closed) {
          void this.flush();
        } else if (this.timer === null) {
          this.schedule(0);
        }
      }
    }
  }

  /** The screen is going: whatever is waiting is sent now, and no timer runs after this. */
  leave(): void {
    const waiting = this.timer !== null;
    this.clearTimer();
    this.closed = true;
    if (waiting && this.stopState() === null) {
      void this.flush();
    }
  }

  // ---- Saving ----

  private schedule(delay: number): void {
    if (this.closed) {
      return;
    }
    this.clearTimer();
    this.waiting.set(true);
    this.timer = setTimeout(() => {
      this.timer = null;
      void this.flush();
    }, delay);
  }

  private clearTimer(): void {
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
  }

  private async flush(): Promise<void> {
    if (this.inFlight() || this.acting) {
      this.again = true;
      return;
    }
    this.again = false;
    this.waiting.set(false);
    if (this.stopState() !== null) {
      return;
    }
    if (this.outstandingState() === null && !this.prepare()) {
      return;
    }
    await this.send(this.outstandingState() as OutstandingPostSave);
  }

  /** Makes the next save from the form, if there is one to make. */
  private prepare(): boolean {
    const base = this.baseState();
    const fields = this.fieldsState();
    if (fields.title.trim() === '') {
      // A post is made with its title (PP5.6), and keeps one: until there is one, the form is kept here only.
      this.localErrors.set(base === null ? {} : { title: NEEDS_TITLE });
      return false;
    }
    this.localErrors.set({});
    if (base !== null && !differsFrom(fields, base)) {
      this.deps.drafts.remove(this.account, this.slug, base.id);
      return false;
    }
    this.outstandingState.set({
      key: this.deps.newKey(),
      version: base?.version ?? null,
      content: contentOf(fields),
      sentAt: new Date(this.now()).toISOString(),
    });
    this.keep();
    return true;
  }

  private async send(save: OutstandingPostSave): Promise<void> {
    const base = this.baseState();
    this.inFlight.set(true);
    let result: ApiResult<PostDetail>;
    try {
      result =
        base === null
          ? await this.deps.posts.create(this.slug, save.content, save.key)
          : await this.deps.posts.update(
              this.slug,
              base.id,
              save.version ?? '',
              save.content,
              save.key,
            );
    } finally {
      this.inFlight.set(false);
    }
    if (result.ok) {
      this.saved(result.value);
    } else {
      this.failed(result.problem);
    }
    if (this.again && this.stopState() === null && !this.retrying()) {
      this.schedule(0);
    }
  }

  private saved(post: PostDetail): void {
    const first = this.baseState() === null;
    this.outstandingState.set(null);
    this.attempts = 0;
    this.retrying.set(false);
    this.serverErrors.set({ slots: {}, elsewhere: [] });
    this.refusalState.set(null);
    this.baseState.set(post);
    // The address the server made for a new post is the form's now, unless one was typed meanwhile.
    if (first && this.fieldsState().slug.trim() === '') {
      this.fieldsState.set({ ...this.fieldsState(), slug: post.slug });
    }
    // So is the writer it settled on (PP5.6: the person who made it). A new post's form holds none - no byline is
    // chosen before a post exists (PP5.20) - and without this the next save would send none and clear it.
    if (first && this.fieldsState().authorId === '') {
      this.fieldsState.set({ ...this.fieldsState(), authorId: post.authorId ?? '' });
    }
    // What the answer does not hold yet is still to be saved: typed while the save was on its way.
    this.edited = new Set(changedFields(fieldsFrom(post), this.fieldsState()));
    if (first) {
      this.deps.drafts.remove(this.account, this.slug, null);
      if (!this.closed) {
        this.deps.created(post);
      }
    }
    if (differsFrom(this.fieldsState(), post)) {
      this.keep();
      this.again = true;
    } else {
      this.deps.drafts.remove(this.account, this.slug, post.id);
    }
  }

  /**
   * The post as the server now holds it becomes the form and the base, with nothing waiting: after a version is put
   * back, or after the newest copy replaced one with no edits of the person's in it.
   */
  private adopt(post: PostDetail): void {
    this.clearTimer();
    this.waiting.set(false);
    this.again = false;
    this.attempts = 0;
    this.retrying.set(false);
    this.outstandingState.set(null);
    this.edited.clear();
    this.localErrors.set({});
    this.serverErrors.set({ slots: {}, elsewhere: [] });
    this.refusalState.set(null);
    this.stopState.set(null);
    this.baseState.set(post);
    this.fieldsState.set(fieldsFrom(post));
    this.deps.drafts.remove(this.account, this.slug, post.id);
  }

  private snapshot(): PostDraft | null {
    if (!this.hasEdits()) {
      return null;
    }
    const base = this.baseState();
    return {
      postId: base?.id ?? null,
      baseVersion: base?.version ?? null,
      fields: this.fieldsState() as unknown as Readonly<Record<string, unknown>>,
      edited: [...this.edited],
      outstanding: this.outstandingState(),
    };
  }

  /** A waiting save kept here, unless it is so old the server may have forgotten its key. */
  private fresh(save: OutstandingPostSave | null): OutstandingPostSave | null {
    if (save === null) {
      return null;
    }
    const sentAt = Date.parse(save.sentAt);
    if (Number.isNaN(sentAt) || this.now() - sentAt > STALE_SAVE_MS) {
      this.refusalState.set(STALE_SAVE);
      return null;
    }
    return save;
  }

  private failed(problem: ApiProblem): void {
    if (problem.status === 401) {
      this.clearTimer();
      this.deps.signedOut(problem);
      return;
    }
    if (
      problem.status === 0 ||
      problem.status >= 500 ||
      problem.status === 408 ||
      problem.status === 429 ||
      (problem.status === 409 && problem.code === 'idempotency-key-in-use')
    ) {
      // It may have landed: the same save goes again, and nothing newer goes before it.
      const delay =
        problem.retryAfter !== undefined
          ? problem.retryAfter * 1000
          : RETRY_DELAYS_MS[Math.min(this.attempts, RETRY_DELAYS_MS.length - 1)];
      this.attempts += 1;
      this.retrying.set(true);
      this.schedule(delay);
      return;
    }
    // Any other answer is final for this save: the server keeps that refusal against its key.
    this.outstandingState.set(null);
    this.attempts = 0;
    this.retrying.set(false);
    this.keep();
    if (problem.code === UNEXPECTED_CODE && problem.status >= 200 && problem.status < 300) {
      // The save landed but its answer could not be read: the post is read again for its version.
      void this.landedUnread(problem);
      return;
    }
    this.refused(problem);
  }

  private async landedUnread(problem: ApiProblem): Promise<void> {
    const base = this.baseState();
    const result = base === null ? null : await this.deps.posts.get(this.slug, base.id);
    if (result?.ok) {
      this.saved(result.value);
    } else {
      this.refusalState.set(problem.title);
    }
  }

  private refused(problem: ApiProblem): void {
    if (problem.status === 401) {
      this.deps.signedOut(problem);
      return;
    }
    switch (problem.code) {
      case POST_CHANGED_CODE:
        this.stopState.set('changed');
        return;
      case POST_DELETED_CODE:
        this.stopState.set('deleted');
        return;
      case POST_NOT_FOUND_CODE:
      case 'not-found':
      case 'site-not-found':
        this.stopState.set('gone');
        return;
    }
    if (problem.errors !== undefined && Object.keys(problem.errors).length > 0) {
      this.serverErrors.set(placeErrors(problem.errors));
      this.refusalState.set(null);
    } else {
      // A taken address and the like say what is wrong in the API's own words.
      this.serverErrors.set(
        problem.code === 'post-slug-taken'
          ? { slots: { slug: problem.title }, elsewhere: [] }
          : { slots: {}, elsewhere: [] },
      );
      this.refusalState.set(problem.code === 'post-slug-taken' ? null : problem.title);
    }
  }

  /** The newest copy of the post, or null when it could not be read (and the screen says why). */
  private async reread(): Promise<PostDetail | null> {
    const base = this.baseState();
    if (base === null) {
      return null;
    }
    const result = await this.deps.posts.get(this.slug, base.id);
    if (!result.ok) {
      this.refused(result.problem);
      return null;
    }
    this.baseState.set(result.value);
    this.serverErrors.set({ slots: {}, elsewhere: [] });
    this.refusalState.set(null);
    if (result.value.deletedAt !== null) {
      this.stopState.set('deleted');
      return null;
    }
    return result.value;
  }

  private keep(): void {
    const base = this.baseState();
    this.deps.drafts.write(this.account, this.slug, base?.id ?? null, {
      postId: base?.id ?? null,
      baseVersion: base?.version ?? null,
      fields: this.fieldsState() as unknown as Readonly<Record<string, unknown>>,
      edited: [...this.edited],
      outstanding: this.outstandingState(),
    });
  }
}
