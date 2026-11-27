import { computed, signal } from '@angular/core';
import type { PpSaveState } from '@pantrypress/ui';
import { type ApiProblem, type ApiResult, UNEXPECTED_CODE } from '../../core/api/api-problem';
import type { OutstandingPostSave, PostDraft, PostDrafts } from '../../core/posts/post-drafts';
import {
  POST_CHANGED_CODE,
  POST_DELETED_CODE,
  POST_NOT_FOUND_CODE,
  type PostDetail,
  type PostsClient,
} from '../../core/posts/posts-client';
import {
  changedFields,
  contentOf,
  differsFrom,
  EMPTY_FIELDS,
  fieldsFrom,
  fieldsOf,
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
  "Another post now uses this post's web address. Change that post's address, or delete it, then put this one back.";
export const STALE_SAVE =
  "We couldn't confirm your last save. If this post is already in your list, open it there instead.";

/**
 * Why saving has stopped until the person decides: the post changed somewhere else (`changed`), it is in the trash
 * (`deleted`), or there is no such post on this site any more (`gone`).
 */
export type PostSaveStop = 'changed' | 'deleted' | 'gone';

/** What the screen shows of saving. `none` shows nothing: a new post with no title yet. */
export type PostSaveView =
  { readonly state: 'none' } | { readonly state: PpSaveState; readonly detail?: string };

export interface PostAutosaveDeps {
  readonly posts: Pick<PostsClient, 'get' | 'create' | 'update' | 'restore'>;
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
    const fields = draft === null ? null : restoreFields(draft.fields);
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
    const fields = draft === null ? null : restoreFields(draft.fields);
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
    const fields = restoreFields(kept.fields);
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

  /** Puts the post back from the trash, then saves the edits kept here over it. */
  async restore(): Promise<boolean> {
    const base = this.baseState();
    if (base === null) {
      return false;
    }
    const result = await this.deps.posts.restore(this.slug, base.id, this.deps.newKey());
    if (!result.ok) {
      if (result.problem.code === 'post-slug-taken') {
        // The address is this post's own and cannot be changed in the trash: the other post has to move.
        this.refusalState.set(RESTORE_TAKEN);
        return false;
      }
      this.refused(result.problem);
      return false;
    }
    await this.keepMine();
    return true;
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
    if (this.inFlight()) {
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
      content: contentOf(fields, base),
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
