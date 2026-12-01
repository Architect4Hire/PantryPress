import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  input,
  model,
  output,
  signal,
  untracked,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  PpButton,
  PpDialog,
  PpDrawer,
  PpField,
  PpNotice,
  PpProgress,
  type PpRadioOption,
  PpRadioGroup,
  PpStatusPill,
  PpTextarea,
  PpTextField,
  PpToaster,
} from '@pantrypress/ui';
import type { ApiProblem, ApiResult } from '../../../core/api/api-problem';
import {
  POST_ALREADY_LIVE_CODE,
  POST_DELETED_CODE,
  POST_NOT_FOUND_CODE,
  POST_NOT_PUBLISHED_CODE,
  POST_NOT_READY_CODE,
  POST_NOT_SUBMITTED_CODE,
  POST_SCHEDULED_CODE,
  REVIEW_REQUIRED_CODE,
  type PostChanged,
  type PostDetail,
  type PostPublished,
  type PostReadiness,
  type PostReadinessItem,
  type PostScheduled,
  PostsClient,
} from '../../../core/posts/posts-client';
import { AccountClient } from '../../../core/session/account-client';
import { SessionClient } from '../../../core/session/session-client';
import type { SiteDetail } from '../../../core/sites/sites-client';
import type { PostAutosave } from '../post-autosave';
import {
  addDays,
  fieldError,
  instantWords,
  isLive,
  type ItemTarget,
  MAX_REVIEW_NOTE,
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

type Readiness =
  | { readonly kind: 'idle' }
  | { readonly kind: 'saving' }
  | { readonly kind: 'unsaved'; readonly needsFixing: boolean }
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly value: PostReadiness }
  | { readonly kind: 'failed' };

type When = 'now' | 'later';

/** The panel's one primary action, and why it can't be taken yet, if it can't. */
interface Primary {
  readonly label: string;
  readonly busy: string;
  readonly run: () => void;
  readonly blockedBy: string | null;
}

/** A refused action that might be answered after its drawer was closed: said either way. */
const LOST = "We couldn't reach PantryPress, so we don't know yet whether that worked. Try again.";

/** How many pages of history are read for the address readers were last shown, before giving up on saying it. */
const HISTORY_PAGES = 5;

const BLOCKED = "Put right what's marked “Must fix” first.";

/** One listed item, as the panel shows it. */
interface ShownItem {
  readonly item: PostReadinessItem;
  /** Where to go for it, or null when there is nowhere - or when it is not this caller's to put right. */
  readonly target: ItemTarget | null;
  /** Who can put it right instead, when the caller cannot (PP5.20); null when it is theirs. */
  readonly who: string | null;
}

/**
 * The publish panel (PP5.18; POST-005, POST-006, POST-010, BIZ-001): one drawer for everything between a saved post and
 * its readers. It says where the post stands, lists what the readiness check found - each item with a way to the box or
 * block it names - and offers one primary action, which is the "one confirmed action" of BIZ-001:
 *
 * - publish now or set a time (in the site's zone, never the browser's), publish changes to a live post, take it down;
 * - for an Author on a blog that asks for review, submit it instead; for an Editor or Owner, approve or send back a post
 *   waiting for review;
 * - a schedule that passed without publishing is said plainly, with what to do now.
 *
 * Every action waits for the editor's saves first (`PostAutosave.act`), so it is taken on what the person sees, at the
 * version saving last read. One `Idempotency-Key` per request, kept for its retry and renewed after any refusal, since a
 * refusal is replayed for its key. What the caller may do is the server's to decide; the panel only chooses what to offer.
 */
@Component({
  selector: 'ppa-post-publish-panel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PpButton,
    PpDialog,
    PpDrawer,
    PpField,
    PpNotice,
    PpProgress,
    PpRadioGroup,
    PpStatusPill,
    PpTextarea,
    PpTextField,
    ReactiveFormsModule,
    RouterLink,
  ],
  templateUrl: './post-publish-panel.html',
  styleUrl: './post-publish-panel.css',
})
export class PostPublishPanel {
  private readonly posts = inject(PostsClient);
  private readonly accounts = inject(AccountClient);
  private readonly sessions = inject(SessionClient);
  private readonly toaster = inject(PpToaster);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly open = model(false);
  /** The editor's saving, which every action waits for and carries on from. */
  readonly autosave = input.required<PostAutosave>();
  readonly site = input.required<SiteDetail>();
  /** Now, from the editor's clock, so a schedule passing while the screen is open is seen. */
  readonly now = input.required<number>();
  /** Whether the post was missed, as the server answered after its time (the editor asks). */
  readonly missed = input(false);

  /** The person asked to be taken to an item's place: the drawer closes first. */
  readonly goTo = output<ItemTarget>();
  /** The post moved under the editor (an answer, or a newer copy): its boxes show it now. */
  readonly changed = output<void>();

  protected readonly maxNote = MAX_REVIEW_NOTE;
  protected readonly readiness = signal<Readiness>({ kind: 'idle' });
  /** The slug readers were last shown the post at, from its newest published version; null until known. */
  private readonly shownSlug = signal<string | null>(null);
  protected readonly busy = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  /** Something done while the panel stays open: a cancelled time, an email sent again. */
  protected readonly done = signal<string | null>(null);
  protected readonly dateError = signal<string | null>(null);
  protected readonly timeError = signal<string | null>(null);
  protected readonly confirmingTakeDown = signal(false);
  protected readonly sendingBack = signal(false);
  protected readonly noteError = signal<string | null>(null);
  /** The site (by slug) that answered `review-required`: it asks for review now, though it was read before it did. */
  private readonly reviewNow = signal<string | null>(null);

  protected readonly when = new FormControl<When>('now', { nonNullable: true });
  protected readonly date = new FormControl('', { nonNullable: true });
  protected readonly time = new FormControl('', { nonNullable: true });
  protected readonly note = new FormControl('', { nonNullable: true });
  protected readonly whenValue = signal<When>('now');

  protected readonly whenOptions = computed<readonly PpRadioOption<When>[]>(() => [
    { value: 'now', label: 'Now' },
    {
      value: 'later',
      label: 'Later',
      hint: `At a time you choose, in ${zoneWords(this.site().timeZone)}.`,
    },
  ]);

  /**
   * One key per request - the action and what it asks, at the post's version - kept until a final answer, so a retry
   * after a lost answer is the same request, and a request that changed is never sent under an old key.
   */
  private key: { readonly id: string; readonly version: string; readonly key: string } | null =
    null;
  /** The answer that is current: a reopened panel's older reads are let go. */
  private reading = 0;

  protected readonly post = computed(() => this.autosave().base());
  protected readonly zone = computed(() => zoneWords(this.site().timeZone));
  protected readonly mode = computed(() => {
    const post = this.post();
    const site = this.site();
    return post === null ? 'publish' : panelMode(post, site.role, this.asksForReview());
  });
  private readonly asksForReview = computed(
    () => this.site().reviewRequired || this.reviewNow() === this.site().slug,
  );
  protected readonly heading = computed(() =>
    this.mode() === 'submit' ? 'Submit for review' : 'Publish',
  );
  /** Saving or checking: what the person would press on is not known yet. */
  protected readonly checking = computed(() => {
    const kind = this.readiness().kind;
    return kind === 'saving' || kind === 'loading';
  });
  /** An Author who may publish may still ask for a review first (POST-010: anyone may submit). */
  protected readonly mayAskForReview = computed(() => {
    const post = this.post();
    return (
      post !== null &&
      this.mode() === 'publish' &&
      this.site().role === 'author' &&
      post.review !== 'submitted' &&
      post.status !== 'scheduled'
    );
  });
  protected readonly live = computed(() => {
    const post = this.post();
    return post !== null && isLive(post.status);
  });
  protected readonly items = computed<readonly ShownItem[]>(() => {
    const readiness = this.readiness();
    const role = this.site().role;
    if (readiness.kind !== 'ready') {
      return [];
    }
    return readiness.value.items.map((item) => {
      // Somebody else's to put right: it is still listed, and says who, but leads nowhere - the box is not there.
      const who = whoFixes(item.code, role);
      return { item, who, target: who === null ? targetOf(item.path) : null };
    });
  });
  protected readonly needsFixing = computed(() => {
    const readiness = this.readiness();
    return readiness.kind === 'unsaved' && readiness.needsFixing;
  });
  protected readonly blocked = computed(() =>
    this.items().some(({ item }) => item.severity === 'blocking'),
  );
  protected readonly missedReason = computed(() => {
    const readiness = this.readiness();
    return missedWords(
      readiness.kind === 'ready' ? readiness.value.items : null,
      this.site().role,
      this.asksForReview(),
    );
  });

  /** Where readers find a live post: where they were last shown it, never the address being edited. Null until known. */
  protected readonly liveAddress = computed(() => {
    const slug = this.shownSlug();
    return this.live() && slug !== null ? `${this.site().host}/${slug}/` : null;
  });
  /** The address readers were last shown, when the post has moved from it since: publishing leaves it leading here. */
  protected readonly oldAddress = computed(() => {
    const slug = this.shownSlug();
    const post = this.post();
    return slug === null || post === null || slug === post.slug
      ? null
      : `${this.site().host}/${slug}/`;
  });

  /** Where the post stands, in a sentence. */
  protected readonly standing = computed(() => {
    const post = this.post();
    if (post === null) {
      return '';
    }
    switch (post.status) {
      case 'draft':
        return 'This post is a draft. Nobody sees it yet.';
      case 'scheduled':
        if (this.missed()) {
          return 'Nobody sees this post yet.';
        }
        return post.scheduledAt === null
          ? 'This post is set to publish later.'
          : `This post is set to publish ${this.at(post.scheduledAt)}.`;
      case 'publishing': {
        const address = this.liveAddress();
        return `Published, and on its way to your blog.${
          address === null ? '' : ` Readers will find it at ${address}.`
        }`;
      }
      case 'published':
        return 'Readers see this post as it was last published. Changes made since are not shown to them yet.';
      case 'unpublished':
        return "This post is taken down. Readers don't see it, and everything in it is kept.";
    }
  });

  /** Whether "Now" and "Later" are offered: a post readers don't see yet, by someone who publishes or approves it. */
  protected readonly offersTime = computed(() => this.mode() !== 'submit' && !this.live());

  protected readonly primary = computed<Primary | null>(() => {
    const post = this.post();
    if (post === null) {
      return null;
    }
    const blockedBy = this.blocked() ? BLOCKED : null;
    switch (this.mode()) {
      case 'submit':
        if (post.status === 'scheduled') {
          return {
            label: 'Cancel the time',
            busy: 'unschedule',
            run: () => void this.unschedule(),
            blockedBy: null,
          };
        }
        if (post.review === 'submitted') {
          return null;
        }
        return {
          label: post.review === 'returned' ? 'Submit again' : 'Submit for review',
          busy: 'submit',
          run: () => void this.submit(),
          blockedBy,
        };
      case 'approve':
        if (this.offersTime() && this.whenValue() === 'later') {
          return {
            label: 'Approve for this time',
            busy: 'schedule',
            run: () => void this.schedule(),
            blockedBy,
          };
        }
        return {
          label: 'Approve and publish',
          busy: 'approve',
          run: () => void this.publish('approve'),
          blockedBy,
        };
      case 'publish':
        if (this.live()) {
          return {
            label: 'Publish changes',
            busy: 'publish',
            run: () => void this.publish('publish'),
            blockedBy,
          };
        }
        if (this.whenValue() === 'later') {
          return {
            label: post.status === 'scheduled' ? 'Change the time' : 'Schedule',
            busy: 'schedule',
            run: () => void this.schedule(),
            blockedBy,
          };
        }
        return {
          label: 'Publish now',
          busy: 'publish',
          run: () => void this.publish('publish'),
          blockedBy,
        };
    }
  });

  constructor() {
    const when = this.when.valueChanges.subscribe((value) => this.whenValue.set(value));
    // Each time the panel opens it starts from the post as it is: its time in the boxes, and a fresh check.
    let wasOpen = false;
    effect(() => {
      const open = this.open();
      untracked(() => {
        if (open && !wasOpen) {
          this.start();
        }
        if (!open) {
          this.reading++;
        }
        wasOpen = open;
      });
    });
    inject(DestroyRef).onDestroy(() => when.unsubscribe());
  }

  /** The post's time in the site's words and zone. */
  protected at(instant: string): string {
    const site = this.site();
    return `${instantWords(instant, site.timeZone, site.locale)}, ${this.zone()}`;
  }

  /** A post waiting for review, in a sentence: since when, and that it can still be changed. */
  protected waiting(post: PostDetail): string {
    const since = post.reviewChangedAt === null ? '' : ` since ${this.at(post.reviewChangedAt)}`;
    return `Waiting for review${since}. It can still be changed meanwhile; what's approved is what it says then.`;
  }

  protected severityWords(item: PostReadinessItem): string {
    return item.severity === 'blocking' ? 'Must fix' : 'Worth a look';
  }

  protected place(target: ItemTarget): string {
    return placeWords(target);
  }

  /**
   * The first box or block with something to fix before the post can be saved. A byline a save refused is skipped for
   * an Author, who is offered no box for it (PP5.20); the editor shows them the message beside their byline sentence.
   */
  protected showMarked(): void {
    const role = this.site().role;
    const marked = Object.keys(this.autosave().errors().slots)
      .filter((field) => !(field === 'authorId' && role === 'author'))
      .map((field) => targetOf(field))
      .find((target) => target !== null);
    this.show(marked ?? { kind: 'field', field: 'title' });
  }

  /** The caller's own confirmation email, sent again: nothing else on this screen puts that item right. */
  protected async resendEmail(): Promise<void> {
    const email = this.sessions.session()?.email;
    if (!email || this.busy() !== null) {
      return;
    }
    this.busy.set('resend');
    this.error.set(null);
    this.done.set(null);
    const result = await this.accounts.resendVerification(email);
    this.busy.set(null);
    if (result.ok) {
      this.done.set('If your address still needs confirming, a new email is on its way.');
    } else {
      this.say(result.problem.title);
    }
  }

  protected show(target: ItemTarget): void {
    this.open.set(false);
    this.goTo.emit(target);
  }

  protected retryCheck(): void {
    void this.check();
  }

  protected askTakeDown(): void {
    this.error.set(null);
    this.confirmingTakeDown.set(true);
  }

  protected takeDownClosed(open: boolean): void {
    if (!open) {
      this.confirmingTakeDown.set(false);
    }
  }

  protected askSendBack(): void {
    this.error.set(null);
    this.noteError.set(null);
    this.sendingBack.set(true);
  }

  protected sendBackClosed(open: boolean): void {
    if (!open) {
      this.sendingBack.set(false);
    }
  }

  // ---- Actions ----

  protected async publish(action: 'publish' | 'approve'): Promise<void> {
    const site = this.site();
    const before = this.post()?.status;
    const oldAddress = this.oldAddress();
    await this.run<PostPublished>(
      action,
      (post, key) => this.posts.publish(site.slug, post.id, post.version, key, action),
      (published) => {
        const moved =
          published.changed && oldAddress !== null ? ' Its old address now leads here.' : '';
        let message: string;
        if (!published.changed) {
          message = 'Readers are already shown exactly this.';
        } else if (action === 'approve') {
          message = `Approved and published.${moved}`;
        } else if (before !== undefined && isLive(before)) {
          message = `Your changes are published.${moved}`;
        } else {
          message = `Published. Your post is on its way to your blog.${moved}`;
        }
        this.finish(message);
      },
    );
  }

  protected async schedule(): Promise<void> {
    const site = this.site();
    const date = this.date.value;
    const time = this.time.value;
    this.dateError.set(date === '' ? 'Choose a day.' : null);
    this.timeError.set(time === '' ? 'Choose a time.' : null);
    if (date === '' || time === '') {
      this.focusInvalid();
      return;
    }
    await this.run<PostScheduled>(
      `schedule:${date}T${time}`,
      (post, key) => this.posts.schedule(site.slug, post.id, post.version, date, time, key),
      (scheduled) => {
        const when = `${instantWords(scheduled.scheduledAt, scheduled.timeZone, site.locale)}, ${zoneWords(scheduled.timeZone)}`;
        // A time a daylight saving change skips moves forward by the gap: say so, so nobody is surprised.
        const shifted =
          scheduled.localTime !== time
            ? ` The clocks change that night, so ${timeWords(time, site.locale)} doesn't happen; it's set for ${timeWords(scheduled.localTime, site.locale)}.`
            : '';
        this.finish(
          scheduled.changed ? `Set to publish ${when}.${shifted}` : `It's already set for ${when}.`,
        );
      },
    );
  }

  protected async unschedule(): Promise<void> {
    const site = this.site();
    await this.run<PostChanged>(
      'unschedule',
      (post, key) => this.posts.act(site.slug, post.id, 'unschedule', post.version, key),
      (result) => {
        // The panel stays open: a cancelled time is usually followed by another choice - now, a new time, or review.
        this.done.set(
          !result.changed
            ? 'This post was not set for a time.'
            : result.current.status === 'unpublished'
              ? 'The time is cancelled. Your post stays taken down.'
              : 'The time is cancelled. Your post is a draft again.',
        );
        // The button that asked is gone with the time: focus waits on where the post now stands.
        this.focusSoon('#publish-standing-heading');
        this.when.setValue('now');
      },
    );
  }

  protected async takeDown(): Promise<void> {
    const site = this.site();
    await this.run<PostChanged>(
      'unpublish',
      (post, key) => this.posts.act(site.slug, post.id, 'unpublish', post.version, key),
      (result) => {
        this.confirmingTakeDown.set(false);
        this.finishAfterQuestion(
          result.changed
            ? "Your post is taken down. Readers won't see it; you can publish it again at any time."
            : 'This post was already taken down.',
        );
      },
      () => this.confirmingTakeDown.set(false),
    );
  }

  protected async submit(): Promise<void> {
    const site = this.site();
    await this.run<PostChanged>(
      'submit',
      (post, key) => this.posts.act(site.slug, post.id, 'submit', post.version, key),
      (result) =>
        this.finish(
          result.changed
            ? 'Sent for review. An editor or owner of this blog will look at it.'
            : 'This post is already waiting for review.',
        ),
    );
  }

  protected async sendBack(): Promise<void> {
    const site = this.site();
    const note = this.note.value;
    if (note.length > MAX_REVIEW_NOTE) {
      this.noteError.set(`Keep the note to ${MAX_REVIEW_NOTE.toLocaleString()} characters.`);
      return;
    }
    this.noteError.set(null);
    await this.run<PostChanged>(
      `return:${note}`,
      (post, key) => this.posts.sendBack(site.slug, post.id, post.version, note, key),
      () => {
        this.sendingBack.set(false);
        this.note.setValue('');
        this.finishAfterQuestion('Sent back to its writer.');
      },
      (problem) => {
        const message = problem === null ? null : fieldError(problem, 'note');
        if (message !== null && this.sendingBack()) {
          this.noteError.set(message);
          return;
        }
        this.sendingBack.set(false);
      },
    );
  }

  /**
   * One action, through the editor's saving: the answer's post becomes the one saving carries on from, and anything else
   * is said here in plain words. `stopped` is called when the action ended without its answer (with the refusal, if any).
   */
  private async run<T extends { readonly current: PostDetail }>(
    id: string,
    call: (post: PostDetail, key: string) => Promise<ApiResult<T>>,
    done: (value: T) => void,
    stopped?: (problem: ApiProblem | null) => void,
  ): Promise<void> {
    if (this.busy() !== null) {
      return;
    }
    this.busy.set(id.split(':')[0]);
    this.error.set(null);
    this.done.set(null);
    let outcome;
    try {
      outcome = await this.autosave().act(this.keyFor(id), call);
    } finally {
      this.busy.set(null);
    }
    switch (outcome.kind) {
      case 'done':
        this.key = null;
        this.changed.emit();
        done(outcome.value);
        return;
      case 'changed':
        this.key = null;
        this.changed.emit();
        stopped?.(null);
        this.say(
          'This post changed since you opened it, so nothing was done. The newest copy is shown: look it over and try again.',
        );
        this.recheck();
        return;
      case 'landed':
        // The server did it and only its answer was lost on us: the post on screen now is the one it left.
        this.key = null;
        this.changed.emit();
        stopped?.(null);
        this.finishAfterQuestion('That went through. Your post is shown as it is now.');
        return;
      case 'stopped':
        // The trash, or a post no longer here: the editor's own notice says which.
        this.key = null;
        this.changed.emit();
        stopped?.(null);
        this.open.set(false);
        return;
      case 'unsaved':
        // Nothing was sent, so the key of a lost answer still stands for its retry.
        stopped?.(null);
        this.say(
          outcome.needsFixing
            ? "Your post has something to fix before it can be saved, so nothing was done. It's marked on the page."
            : "Your latest changes aren't saved yet, so nothing was done. Try again in a moment.",
        );
        return;
      case 'failed':
        if (outcome.problem.status === 401) {
          // Signing in again is under way; the edits are kept on this device.
          return;
        }
        if (!outcome.again) {
          this.key = null;
        }
        stopped?.(outcome.problem);
        await this.refused(outcome.problem, outcome.again);
        return;
    }
  }

  private async refused(problem: ApiProblem, again: boolean): Promise<void> {
    if (again || mayRetry(problem)) {
      // Too many tries, and nothing was done; or the first try is still running: only the rest is not known.
      if (problem.status === 429) {
        this.say(
          problem.retryAfter === undefined
            ? 'That was a lot of tries at once, so nothing was done. Wait a moment and try again.'
            : `That was a lot of tries at once, so nothing was done. Try again in ${waitWords(problem.retryAfter)}.`,
        );
      } else {
        this.say(problem.status === 409 ? problem.title : LOST);
      }
      return;
    }
    const date = fieldError(problem, 'date');
    const time = fieldError(problem, 'time');
    if (date !== null || time !== null) {
      this.dateError.set(date);
      this.timeError.set(time);
      if (this.open()) {
        this.focusInvalid();
      } else {
        this.say(date ?? time ?? '');
      }
      return;
    }
    if (fieldError(problem, 'note') !== null && this.sendingBack()) {
      return;
    }
    this.say(refusalWords(problem));
    switch (problem.code) {
      case POST_NOT_READY_CODE:
        this.recheck();
        return;
      case REVIEW_REQUIRED_CODE:
        this.reviewNow.set(this.site().slug);
        return;
      case POST_NOT_SUBMITTED_CODE:
      case POST_ALREADY_LIVE_CODE:
      case POST_NOT_PUBLISHED_CODE:
      case POST_SCHEDULED_CODE:
        // Someone else moved the post meanwhile: the newest copy, so what is offered fits it.
        await this.autosave().refresh();
        this.changed.emit();
        return;
    }
  }

  private keyFor(id: string): (version: string) => string {
    return (version) => {
      if (this.key?.id !== id || this.key.version !== version) {
        this.key = { id, version, key: `post-${id.split(':')[0]}-${crypto.randomUUID()}` };
      }
      return this.key.key;
    };
  }

  /** A final answer: said in a toast, and the panel closes so the post is in front of the person again. */
  private finish(message: string, success = true): void {
    this.toaster.show({ message, tone: success ? 'success' : 'info' });
    this.open.set(false);
  }

  /** The question closes first and gives focus back to the drawer; the drawer closes after that close has run. */
  private finishAfterQuestion(message: string): void {
    this.toaster.show({ message, tone: 'success' });
    setTimeout(() => this.open.set(false));
  }

  /** Why something wasn't done: in the panel while it is open, else in a toast that stays (History's way). */
  private say(message: string): void {
    if (this.open()) {
      this.error.set(message);
    } else {
      this.toaster.show({ message, tone: 'danger' });
    }
  }

  private focusInvalid(): void {
    this.focusSoon('.time [aria-invalid="true"]');
  }

  private focusSoon(selector: string): void {
    setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus());
  }

  // ---- Reading ----

  private start(): void {
    this.error.set(null);
    this.done.set(null);
    this.dateError.set(null);
    this.timeError.set(null);
    this.shownSlug.set(null);
    const post = this.post();
    const site = this.site();
    if (post?.status === 'scheduled' && post.scheduledAt !== null && !this.missed()) {
      const at = wallClock(post.scheduledAt, site.timeZone);
      this.date.setValue(at.date);
      this.time.setValue(at.time);
      this.when.setValue('later');
    } else {
      this.date.setValue(addDays(todayIn(site.timeZone, this.now()), 1));
      this.time.setValue('09:00');
      this.when.setValue('now');
    }
    void this.check();
  }

  /** Saves what is waiting, then asks what stands between the post and publishing, and where readers last found it. */
  private async check(again = true): Promise<void> {
    const reading = ++this.reading;
    const autosave = this.autosave();
    this.readiness.set({ kind: 'saving' });
    if (!(await autosave.settle())) {
      if (reading === this.reading) {
        this.readiness.set({
          kind: 'unsaved',
          needsFixing: autosave.view().state === 'failed' && autosave.stop() === null,
        });
      }
      return;
    }
    const post = autosave.base();
    if (post === null || reading !== this.reading) {
      return;
    }
    this.readiness.set({ kind: 'loading' });
    const slug = this.site().slug;
    if (post.firstPublishedAt !== null && this.shownSlug() === null) {
      // Beside the check, never ahead of it: a slow history never holds back what can be done.
      void this.findShownSlug(slug, post, reading);
    }
    const result = await this.posts.readiness(slug, post.id);
    if (reading !== this.reading) {
      return;
    }
    if (result.ok) {
      if (again && result.value.version !== post.version) {
        // Someone else saved the post, or its time came: the newest copy, and its own check.
        await autosave.refresh();
        this.changed.emit();
        if (reading === this.reading) {
          await this.check(false);
        }
        return;
      }
      this.readiness.set({ kind: 'ready', value: result.value });
      const found = result.value.items.length;
      this.toaster.announce(
        found === 0
          ? 'Nothing to fix.'
          : found === 1
            ? '1 thing to look at.'
            : `${found} things to look at.`,
      );
      return;
    }
    // The session ended, or the post is gone: reading it again says which, as the editor's own saving would.
    if (
      result.problem.status === 401 ||
      result.problem.code === POST_DELETED_CODE ||
      result.problem.code === POST_NOT_FOUND_CODE
    ) {
      await autosave.refresh();
      this.changed.emit();
      if (autosave.stop() !== null) {
        this.open.set(false);
        return;
      }
    }
    this.readiness.set({ kind: 'failed' });
  }

  /** Checks again while the panel is open. */
  private recheck(): void {
    if (this.open()) {
      void this.check();
    }
  }

  /**
   * The slug readers were last shown the post at, from the newest published version in its history: where a live post
   * is, and, if it has moved since, the address publishing leaves a way from (PP5.15). Unknown is said as nothing.
   */
  private async findShownSlug(slug: string, post: PostDetail, reading: number): Promise<void> {
    let cursor: string | undefined;
    for (let page = 0; page < HISTORY_PAGES; page++) {
      const history = await this.posts.history(slug, post.id, cursor);
      if (!history.ok || reading !== this.reading) {
        return;
      }
      const published = history.value.items.find((item) => item.kind === 'published');
      if (published !== undefined) {
        const compared = await this.posts.compare(slug, post.id, published.id, null);
        if (!compared.ok || reading !== this.reading) {
          return;
        }
        const field = compared.value.fields.find((row) => row.field === 'slug');
        this.shownSlug.set(field?.from ?? null);
        return;
      }
      if (history.value.nextCursor === null || history.value.nextCursor === cursor) {
        return;
      }
      cursor = history.value.nextCursor;
    }
  }
}

/** A wait in plain words, rounded up: "40 seconds", "2 minutes". */
function waitWords(seconds: number): string {
  if (seconds < 60) {
    return seconds === 1 ? '1 second' : `${seconds} seconds`;
  }
  const minutes = Math.ceil(seconds / 60);
  return minutes === 1 ? '1 minute' : `${minutes} minutes`;
}
