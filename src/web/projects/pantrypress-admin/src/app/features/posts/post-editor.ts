import { DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { Title } from '@angular/platform-browser';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  PpButton,
  PpCard,
  PpChipGroup,
  type PpChipOption,
  PpDialog,
  PpDrawer,
  PpEmptyState,
  PpField,
  PpNotice,
  PpPageHeader,
  PpProgress,
  PpSaveStatus,
  PpSelect,
  PpStatusPill,
  PpTextarea,
  PpTextField,
  PpToaster,
} from '@pantrypress/ui';
import type { ApiProblem } from '../../core/api/api-problem';
import { ACCOUNT_PATH } from '../../core/navigation/account-path';
import { SAME_SCREEN_STATE } from '../../core/navigation/same-screen';
import type { BlockDocument } from '../../core/posts/block-document';
import { PostDrafts } from '../../core/posts/post-drafts';
import {
  POST_NOT_FOUND_CODE,
  type PostAuthor,
  type PostDetail,
  type PostImage,
  type PostPutBackAddress,
  type PostTerm,
  type PostTermKind,
  type PostTermRef,
  PostsClient,
} from '../../core/posts/posts-client';
import { SessionClient } from '../../core/session/session-client';
import { signInFor } from '../../core/session/session-guards';
import { DashboardSites } from '../dashboard/dashboard-sites';
import { bylinePicker, bylineWords, WHO_CHOOSES } from './byline';
import { BlockEditor } from './editor/block-editor';
import { PostHistory, type VersionChoice } from './history/post-history';
import { PostAutosave, RESTORE_TAKEN, type VersionRestore } from './post-autosave';
import { EMPTY_FIELDS, type PostField, type PostFields, POST_LIMITS } from './post-form';
import { PostPublishPanel } from './publish/post-publish-panel';
import { PostImagePick } from './post-image-pick';
import { isMissed, type ItemTarget, statusPill } from './publish/publish-panel-state';

/** How often the screen looks at the time, so a schedule that passes while it is open is seen. */
const CLOCK_MS = 30_000;

/** A category's or tag's name, as long as the server takes (`PostTermLimits`). */
const MAX_TERM_NAME = 60;

/** The editor's address for a post the server has not made yet. */
export const NEW_POST = 'new';

/** How long leaving waits for a save on its way before it asks. */
export const LEAVE_WAIT_MS = 3000;

/** What the leave question says, by where saving stands: never a promise the screen cannot keep. */
export const LEAVE_WORDS = {
  waiting: "They're kept on this device, and are saved when you open this post here again.",
  noTitle: "They're kept on this device, and are saved once the post has a title.",
  changed:
    "They're kept on this device. When you open this post again, you'll be asked which copy to keep.",
  deleted: "They're kept on this device, and are saved once you put the post back.",
  gone: "This post is no longer on this site, so what you typed can't be saved. If you leave, it's lost.",
} as const;

/** A final refusal of a version, in plain words: a field error the server named, or its own title. */
function refusalWords(problem: ApiProblem): string {
  const fields = Object.keys(problem.errors ?? {});
  if (fields.some((field) => field.endsWith('.recipeId'))) {
    return "This version has a recipe card for a recipe that isn't on this blog any more, so it can't be put back.";
  }
  if (fields.some((field) => field.endsWith('.mediaId'))) {
    return "This version has a photo this blog can't use, so it can't be put back.";
  }
  return problem.title;
}

function leaveWordsFor(autosave: PostAutosave): string {
  switch (autosave.stop()) {
    case 'changed':
      return LEAVE_WORDS.changed;
    case 'deleted':
      return LEAVE_WORDS.deleted;
    case 'gone':
      return LEAVE_WORDS.gone;
    default:
      return autosave.fields().title.trim() === '' ? LEAVE_WORDS.noTitle : LEAVE_WORDS.waiting;
  }
}

type Loading =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready' }
  | { readonly kind: 'gone' }
  | { readonly kind: 'failed'; readonly problem: ApiProblem };

type Terms =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly items: readonly PostTerm[] }
  | { readonly kind: 'failed' };

/** The people this blog's posts may be by (PP5.19), read only for a caller who may choose one. */
type Writers =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly items: readonly PostAuthor[] }
  | { readonly kind: 'failed' };

/**
 * The post editor (PP5.11, POST-003, POST-004, PNFR-007): one page for one post, under
 * `/dashboard/sites/{siteSlug}/posts/{id}`, or `…/posts/new` for one not made yet. The title and the block editor are
 * the page; a sidebar holds the address, excerpt, categories, tags, byline, and what search engines show.
 *
 * - There is no Save button: every pause is saved (`PostAutosave`), and the header says where saving stands.
 * - A new post is made once it has a title; its address then becomes its own without moving focus.
 * - Leaving with a change not saved yet waits for it a moment, then asks (`unsavedPostGuard`); closing the tab asks the
 *   browser to. Either way the change is kept on this device.
 * - What the caller may do is the API's to say; an Author's own posts are all they reach.
 */
@Component({
  selector: 'ppa-post-editor',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    BlockEditor,
    PpButton,
    PpCard,
    PpChipGroup,
    PpDialog,
    PpDrawer,
    PpEmptyState,
    PpField,
    PpNotice,
    PpPageHeader,
    PpProgress,
    PpSaveStatus,
    PpSelect,
    PpStatusPill,
    PpTextarea,
    PpTextField,
    PostHistory,
    PostImagePick,
    PostPublishPanel,
    ReactiveFormsModule,
    RouterLink,
  ],
  templateUrl: './post-editor.html',
  styleUrl: './post-editor.css',
})
export class PostEditor {
  private readonly posts = inject(PostsClient);
  private readonly drafts = inject(PostDrafts);
  private readonly sessions = inject(SessionClient);
  private readonly sites = inject(DashboardSites);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly toaster = inject(PpToaster);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly editor = viewChild(BlockEditor);

  protected readonly limits = POST_LIMITS;
  protected readonly maxTermName = MAX_TERM_NAME;

  protected readonly site = computed(() => {
    const current = this.sites.current();
    return current.kind === 'ready' ? current.site : null;
  });
  /** Whether the caller holds a role above an Author's. Two separate rules read it; neither is the other's. */
  private readonly aboveAuthor = computed(() => {
    const role = this.site()?.role;
    return role === 'owner' || role === 'editor';
  });
  /** Only an Editor or Owner adds a category or tag (PP5.5); every member files a post under them. */
  protected readonly canAddWords = this.aboveAuthor;
  /**
   * Who may choose a post's byline (SITE-010, PP5.6): an Owner or Editor, over the blog's active members. An Author's
   * posts are their own, so they read the byline as a sentence and the picker is never drawn for them.
   */
  protected readonly canChooseWriter = this.aboveAuthor;
  /** Where the person sets their own name (PP5.19b), linked from under the picker. */
  protected readonly accountPath = ACCOUNT_PATH;
  /** What an Author is told about the byline, the one sentence the publish panel says too. */
  protected readonly whoChooses = WHO_CHOOSES;

  protected readonly loading = signal<Loading>({ kind: 'loading' });
  protected readonly autosave = signal<PostAutosave | null>(null);
  protected readonly resumed = signal(false);
  protected readonly deciding = signal(false);
  protected readonly restoring = signal(false);
  /** The delete question in view (PP5.22): the trash, or what to do first with a post readers see. */
  protected readonly askingDelete = signal<'delete' | 'take-down' | null>(null);
  protected readonly deleting = signal(false);
  protected readonly categories = signal<Terms>({ kind: 'loading' });
  protected readonly tags = signal<Terms>({ kind: 'loading' });
  /** Who the blog's posts may be by (PP5.20): read only for a caller who may choose, so an Author asks for nothing. */
  protected readonly writers = signal<Writers>({ kind: 'loading' });
  protected readonly adding = signal<PostTermKind | null>(null);
  protected readonly addError = signal<Partial<Record<PostTermKind, string>>>({});
  protected readonly leaving = signal(false);
  /** What the leave question says: true for where saving stands. */
  protected readonly leaveWords = signal<string>(LEAVE_WORDS.waiting);
  /** "First published somewhere else?": opened by the person, by an address there, or by an error; closed only by them. */
  protected readonly moreOpen = signal(false);
  /**
   * History (POST-003, PP5.12): the drawer of kept versions, the version open in it (its "Use this version" is in the
   * drawer's footer, so it stays in sight), and the version the person asked to put back.
   */
  protected readonly historyOpen = signal(false);
  protected readonly historySelection = signal<VersionChoice | null>(null);
  protected readonly confirming = signal<VersionChoice | null>(null);
  protected readonly restoringVersion = signal(false);
  /** Publishing (PP5.18): the panel, and now, so a schedule that passes while the screen is open is seen. */
  protected readonly publishOpen = signal(false);
  protected readonly now = signal(Date.now());
  protected readonly versionError = signal<string | null>(null);
  /** The question's refusal is final: trying again would only be refused the same way, so its action is Close. */
  protected readonly versionFinal = signal(false);
  /**
   * One key per request - the version asked for, at the post's version - kept until a final answer, so a retry after a
   * lost answer is the same request, and a request that changed is never sent under an old key.
   */
  private versionKey: {
    readonly id: string;
    readonly version: string;
    readonly key: string;
  } | null = null;
  /** The question was closed while its request was on its way: the answer is said in a toast instead. */
  private closedEarly = false;
  /** The toast offering Undo: dismissed once the post moves on, so Undo never overwrites later writing. */
  private undoToast: number | null = null;
  private answerLeave: ((leave: boolean) => void) | null = null;
  private readonly termKeys: Partial<Record<PostTermKind, { name: string; key: string }>> = {};

  protected readonly form = new FormGroup({
    title: new FormControl('', { nonNullable: true }),
    slug: new FormControl('', { nonNullable: true }),
    excerpt: new FormControl('', { nonNullable: true }),
    authorId: new FormControl('', { nonNullable: true }),
    seoTitle: new FormControl('', { nonNullable: true }),
    metaDescription: new FormControl('', { nonNullable: true }),
    canonicalUrl: new FormControl('', { nonNullable: true }),
    // A post's own images (PP6.1b, PP6.9): a photo and the post's words for it, or none.
    featuredImage: new FormControl<PostImage | null>(null),
    pinnableImage: new FormControl<PostImage | null>(null),
    categoryIds: new FormControl<readonly string[]>([], { nonNullable: true }),
    tagIds: new FormControl<readonly string[]>([], { nonNullable: true }),
  });
  protected readonly newCategory = new FormControl('', { nonNullable: true });
  protected readonly newTag = new FormControl('', { nonNullable: true });

  /** The form as typed, kept as a signal so the page can read it. */
  protected readonly fields = signal<PostFields>(EMPTY_FIELDS);
  /** The body the editor is given: changes only on a load or a decision, never by the editor's own typing. */
  protected readonly body = signal<BlockDocument | null>(null);

  protected readonly base = computed(() => this.autosave()?.base() ?? null);
  protected readonly stop = computed(() => this.autosave()?.stop() ?? null);
  protected readonly isNew = computed(() => this.base() === null);
  protected readonly saveView = computed(
    () => this.autosave()?.view() ?? { state: 'none' as const },
  );
  protected readonly refusal = computed(() => this.autosave()?.refusal() ?? null);
  protected readonly errors = computed(
    () => this.autosave()?.errors() ?? { slots: {}, elsewhere: [] },
  );
  /** Nothing is typed while a version is going back: the boxes would be replaced by its answer (PP5.12). */
  protected readonly locked = computed(
    () => this.stop() === 'deleted' || this.stop() === 'gone' || this.restoringVersion(),
  );
  protected readonly hasEdits = computed(() => this.autosave()?.hasEdits() ?? false);

  /**
   * Whether this post can be deleted at all from here (PP5.22): one that has been saved, is not already in the trash,
   * and is not one readers see or are about to - which is said when the question is asked, never by hiding the action.
   */
  protected readonly canDelete = computed(
    () =>
      this.loading().kind === 'ready' &&
      !this.isNew() &&
      this.stop() !== 'gone' &&
      this.stop() !== 'deleted',
  );

  /** What the delete question says: the trash's own words, or what to do first (PP5.14, PP5.16). */
  protected readonly deleteWords = computed(() => {
    if (this.askingDelete() !== 'take-down') {
      return (
        'Its words, its history, and the categories and tags it carries are all kept, and you can put it back from ' +
        'the trash. Readers see nothing of it while it is in there.'
      );
    }
    if (this.missed()) {
      return 'Its time has passed and nothing was published. Cancel its time first, then delete it.';
    }
    switch (this.base()?.status) {
      case 'scheduled':
        return 'This post is set to publish later. Cancel its time first, then delete it.';
      case 'publishing':
        return 'This post is on its way to your readers. Take it down first, then delete it.';
      default:
        return 'Readers can see this post. Take it down first, then delete it.';
    }
  });

  /** Its own web address was taken while it was in the trash, so putting it back means taking a nearby one (PP5.21). */
  protected readonly addressTaken = computed(() => this.refusal() === RESTORE_TAKEN);

  /** Publishing is offered for a post the server has, while saving it has not stopped (a conflict is decided first). */
  protected readonly canPublish = computed(
    () => this.loading().kind === 'ready' && !this.isNew() && this.stop() === null,
  );
  protected readonly pill = computed(() => {
    const base = this.base();
    return base === null ? null : statusPill(base.status, this.missed());
  });
  /** An Author on a blog that asks for review: what a post is sent back for is to submit it again (POST-010). */
  protected readonly submits = computed(
    () => this.site()?.role === 'author' && this.site()?.reviewRequired === true,
  );
  /**
   * A post still set for a time that has passed: nothing was published (PP5.16). Said only once the server, asked after
   * the time, still says so: the copy on screen cannot know that its time came and it was published.
   */
  protected readonly missed = computed(() => {
    const base = this.base();
    return (
      base !== null &&
      isMissed(base, this.now()) &&
      this.missedRead() === `${base.id} ${base.scheduledAt}`
    );
  });
  private readonly missedRead = signal<string | null>(null);
  private rechecking = false;

  /** Why a version cannot be put back now, in plain words; null when it can. */
  protected readonly restoreBlocked = computed(() => {
    switch (this.stop()) {
      case 'deleted':
        return 'Put the post back from the trash first, then you can use an earlier version.';
      case 'gone':
        return 'This post is no longer on this site.';
      case 'changed':
        return 'Choose which copy of the post to keep first: yours, or the newer one.';
    }
    // Every edit here is saved before a version goes back; one that cannot be saved has to be fixed first.
    return this.saveView().state === 'failed'
      ? "Fix what's marked on the page first, so your latest changes are saved before you go back."
      : null;
  });

  /** The saved title, so the heading never changes under someone typing. */
  protected readonly heading = computed(() => {
    if (this.loading().kind === 'loading') {
      return 'Post';
    }
    const base = this.base();
    return base === null ? 'New post' : base.title;
  });

  protected readonly address = computed(() => {
    const host = this.site()?.host;
    const slug = this.fields().slug.trim();
    return host && slug ? `${host}/${slug}/` : null;
  });

  /** The byline in a sentence, which is what an Author reads (PP5.20): they choose none. */
  protected readonly byline = computed(() =>
    bylineWords(this.base(), this.sessions.session()?.accountId ?? null),
  );

  /**
   * The names the picker offers: the blog's people when they could be read, and otherwise the caller and whoever the
   * post is already by, so a post can always be taken on even while the list is on its way or could not be read.
   */
  protected readonly picker = computed(() => {
    const writers = this.writers();
    return bylinePicker({
      writers: writers.kind === 'ready' ? writers.items : [],
      known: writers.kind === 'ready',
      me: this.sessions.session()?.accountId ?? null,
      authorId: this.fields().authorId,
      authorName: this.base()?.authorName ?? null,
    });
  });
  protected readonly writerOptions = computed(() => this.picker().options);
  /**
   * What the picker says about itself, under the box so a screen reader meets it with the box (the publish panel's
   * "Show me" lands straight on the control): where the name shows, that moving a byline moves who can open the post
   * (SITE-010), and - when it is so - that the post is by somebody the blog no longer offers.
   */
  protected readonly writerHint = computed(() => {
    const kept = this.picker().keptAuthor
      ? " This post is by someone who doesn't write here now; it keeps their name unless you choose someone else."
      : '';
    return `Shown on the post and in search results once it's published. An author can only open a post they're named on.${kept}`;
  });
  /** Whether the byline sentence is about the person reading it, so "Change your name" belongs beside it. */
  protected readonly bylineIsMine = computed(() => {
    const base = this.base();
    const me = this.sessions.session()?.accountId ?? null;
    return base === null || (me !== null && base.authorId === me);
  });

  protected readonly categoryOptions = computed(() =>
    this.options(this.categories(), this.base()?.categories ?? []),
  );
  protected readonly tagOptions = computed(() =>
    this.options(this.tags(), this.base()?.tags ?? []),
  );

  constructor() {
    const title = inject(Title);
    effect(() => {
      const site = this.site();
      const heading = this.heading();
      title.setTitle(
        site ? `${heading} - Posts - ${site.name} - PantryPress` : `${heading} - PantryPress`,
      );
    });

    const edits = this.form.valueChanges.subscribe(() => this.edited());

    // A screen kept for another post's address (Back, Forward) starts again on that post; the address a new post was
    // just given is its own, and changes nothing.
    const params = this.route.paramMap.subscribe((map) => {
      const id = map.get('postId') ?? NEW_POST;
      const current = untracked(this.autosave);
      if (current !== null && current.base()?.id === id) {
        return;
      }
      void this.open(id);
    });

    const view = inject(DOCUMENT).defaultView;
    const online = () => untracked(this.autosave)?.online();
    // Closing the tab or reloading with a change not saved yet: the browser asks. The change is kept here either way.
    const unload = (event: BeforeUnloadEvent) => {
      const autosave = untracked(this.autosave);
      if (autosave?.hasEdits()) {
        autosave.saveNow();
        event.preventDefault();
      }
    };
    view?.addEventListener('online', online);
    view?.addEventListener('beforeunload', unload);
    const clock = setInterval(() => this.now.set(Date.now()), CLOCK_MS);

    inject(DestroyRef).onDestroy(() => {
      edits.unsubscribe();
      params.unsubscribe();
      view?.removeEventListener('online', online);
      view?.removeEventListener('beforeunload', unload);
      clearInterval(clock);
      untracked(this.autosave)?.leave();
      this.answerLeave?.(true);
    });

    // What cannot be saved cannot be changed: boxes go read-only in the template, the chips are disabled.
    effect(() => {
      const locked = this.locked();
      untracked(() => this.lock(locked));
    });

    effect(() => {
      const base = this.base();
      if (base !== null && isMissed(base, this.now()) && !this.missed()) {
        untracked(() => void this.recheck());
      }
    });

    effect(() => {
      if (this.site() !== null) {
        untracked(() => void this.loadTerms());
      }
    });

    // The people a post may be by (PP5.20), asked for only by a caller who may choose one.
    effect(() => {
      if (this.site() !== null && this.canChooseWriter()) {
        untracked(() => void this.loadWriters());
      }
    });

    effect(() => {
      if (this.error('canonicalUrl') || this.fields().canonicalUrl !== '') {
        untracked(() => this.moreOpen.set(true));
      }
    });
  }

  protected toggled(event: Event): void {
    this.moreOpen.set((event.target as HTMLDetailsElement).open);
  }

  /** The error to show under a box, if any. */
  protected error(field: PostField): string | undefined {
    return this.errors().slots[field];
  }

  /** How many characters a box holds, against what search results show. */
  protected shown(text: string, shown: number): string {
    const count = [...text].length;
    return count <= shown
      ? `${count} characters. Search results show about ${shown}.`
      : `${count} characters. Search results show about ${shown}, so the end may be cut off.`;
  }

  protected bodyChanged(body: BlockDocument): void {
    this.edited(body);
  }

  protected async retryLoad(): Promise<void> {
    await this.open(this.route.snapshot.paramMap.get('postId') ?? NEW_POST);
  }

  protected async keepMine(): Promise<void> {
    await this.decide(async (autosave) => {
      await autosave.keepMine();
    });
  }

  protected async useSaved(): Promise<void> {
    await this.decide(async (autosave) => {
      const kept = await autosave.useSaved();
      if (kept !== null) {
        this.toaster.show({
          message: 'Your changes were set aside for the newer copy.',
          tone: 'info',
          action: {
            label: 'Undo',
            run: () => {
              if (autosave === this.autosave()) {
                autosave.bringBack(kept);
                this.sync();
              }
            },
          },
        });
      }
    });
  }

  /**
   * Puts the post back from the trash, at its own address or - once that has been found taken - at one the server
   * settles near it (PP5.21). Either way the edits kept here are saved over it.
   */
  protected async restore(address?: PostPutBackAddress): Promise<void> {
    const autosave = this.autosave();
    if (autosave === null || this.restoring()) {
      return;
    }
    const was = this.base()?.slug ?? null;
    this.restoring.set(true);
    let back: boolean;
    try {
      back = await autosave.restore(address);
    } finally {
      this.restoring.set(false);
    }
    this.sync();
    // A put-back the server settled an address for changed the post's address, so it says where the post is now - the
    // list says the same thing (PP5.22), and a changed address is never left for the Address box alone to show.
    const now = this.base()?.slug ?? null;
    if (back && now !== null && now !== was) {
      this.dismissUndo();
      this.toaster.show({ message: `This post is back, at /${now}/.`, tone: 'success' });
    }
  }

  /** Asks before deleting, because the question is the person's; a post readers see is told what to do first. */
  protected askToDelete(): void {
    const status = this.base()?.status;
    this.askingDelete.set(status === 'draft' || status === 'unpublished' ? 'delete' : 'take-down');
  }

  protected closeDelete(open: boolean): void {
    if (!open && !this.deleting()) {
      this.askingDelete.set(null);
    }
  }

  /** One key per press, as every write of this screen mints one: a retry sends it again, a new press is a new key. */
  private newKey(action: 'delete'): string {
    return `post-${action}-${crypto.randomUUID()}`;
  }

  /** From the take-down question to the panel that takes a post down or cancels its time (PP5.14, PP5.16). */
  protected showWhatToDo(): void {
    this.askingDelete.set(null);
    this.openPublish();
  }

  /** The question's one action: the post goes to the trash, and this screen says so until it is put back. */
  protected async deletePost(): Promise<void> {
    const autosave = this.autosave();
    const post = this.base();
    const site = this.site();
    if (autosave === null || post === null || site === null || this.deleting()) {
      return;
    }
    this.deleting.set(true);
    const result = await this.posts.delete(site.slug, post.id, this.newKey('delete'));
    this.deleting.set(false);
    if (!result.ok) {
      if (result.problem.status === 401) {
        this.signedOut(result.problem);
        return;
      }
      // Published or scheduled somewhere else since this post was read: the API's own words say what to do.
      this.askingDelete.set(null);
      this.toaster.show({ message: result.problem.title, tone: 'danger' });
      return;
    }
    this.askingDelete.set(null);
    autosave.trashed();
    this.sync();
    this.dismissUndo();
    // The question closes first: while it is open the page behind it is inert, so neither the toast's words nor the
    // move of focus would land. The header's Delete has gone with the post, so focus goes to the one way back.
    setTimeout(() => {
      this.undoToast = this.toaster.show({
        message: `“${post.title}” is in the trash.`,
        tone: 'success',
        action: { label: 'Undo', run: () => void this.restore() },
      });
      this.host.nativeElement.querySelector<HTMLElement>('[data-trash-back]')?.focus();
    });
  }

  protected openPublish(): void {
    this.now.set(Date.now());
    this.publishOpen.set(true);
  }

  /** A post whose time has passed is read again: it was published, or it truly was missed. Tried again on each tick. */
  private async recheck(): Promise<void> {
    const autosave = this.autosave();
    if (autosave === null || this.rechecking) {
      return;
    }
    const before = autosave.base()?.version;
    this.rechecking = true;
    try {
      if (!(await autosave.refresh()) || autosave !== this.autosave()) {
        return;
      }
    } finally {
      this.rechecking = false;
    }
    const base = autosave.base();
    this.missedRead.set(base === null ? null : `${base.id} ${base.scheduledAt}`);
    if (base?.version !== before) {
      this.sync();
    }
  }

  /** The panel answered, or read the post again: the boxes show the post as it now stands. */
  protected published(): void {
    this.dismissUndo();
    this.sync();
  }

  /**
   * "Show me" on a readiness item: the box or block it names (PP5.13's hand-off). The drawer closes first and gives
   * focus back to Publish; the place is focused after that close has run, as History's close is.
   */
  protected goTo(target: ItemTarget): void {
    setTimeout(() => {
      if (target.kind === 'block') {
        // A block no longer there (the check was of an older save): the words all the same, never nowhere.
        if (!this.editor()?.goToBlock(target.index)) {
          this.editor()?.goToBlock(0);
        }
        return;
      }
      if (target.field === 'canonicalUrl') {
        this.moreOpen.set(true);
      }
      // The disclosure opens on the next render; the box is found after it.
      setTimeout(() =>
        this.host.nativeElement
          .querySelector<HTMLElement>(`[data-field="${target.field}"]`)
          ?.focus(),
      );
    });
  }

  protected openHistory(): void {
    this.historySelection.set(null);
    this.historyOpen.set(true);
  }

  /** The person chose "Use this version" for the version open in History: ask before putting it back. */
  protected askToUse(): void {
    const choice = this.historySelection();
    if (choice === null || choice.same || this.restoreBlocked() !== null) {
      return;
    }
    this.versionError.set(null);
    this.versionFinal.set(false);
    this.closedEarly = false;
    this.confirming.set(choice);
  }

  /**
   * The question closed - by Cancel, Escape, or its close button. Nothing is put back unless its request is already on
   * its way; then the answer is said in a toast, since the question is gone.
   */
  protected confirmClosed(open: boolean): void {
    if (open) {
      return;
    }
    if (this.restoringVersion()) {
      this.closedEarly = true;
    } else {
      this.versionKey = null;
    }
    this.confirming.set(null);
    this.versionError.set(null);
    this.versionFinal.set(false);
  }

  /** The question's primary action: put the version back, or - after a final refusal - close. */
  protected confirmPrimary(): void {
    if (this.versionFinal()) {
      this.confirmClosed(false);
    } else {
      void this.useVersion();
    }
  }

  protected lowerFirst(words: string): string {
    return words === '' ? words : words[0].toLocaleLowerCase() + words.slice(1);
  }

  /** Puts the chosen version back, once every edit here is saved, and offers to undo it. */
  protected async useVersion(): Promise<void> {
    const choice = this.confirming();
    if (choice === null || this.restoringVersion()) {
      return;
    }
    const outcome = await this.putBack(choice.id);
    if (outcome === null) {
      return;
    }
    switch (outcome.kind) {
      case 'restored': {
        this.finishVersion();
        const { kept } = outcome.restored;
        this.undoToast = this.toaster.show({
          message: outcome.restored.changed
            ? `Version ${choice.number} is back.`
            : `Your post already says what version ${choice.number} says.`,
          tone: 'success',
          action:
            outcome.restored.changed && kept !== null
              ? { label: 'Undo', run: () => void this.undoVersion(kept) }
              : undefined,
        });
        if (!outcome.restored.changed || kept === null) {
          this.undoToast = null;
        }
        return;
      }
      case 'changed':
        this.finishVersion();
        this.toaster.show({
          message:
            'This post changed since you opened it, so nothing was put back. The newest copy is shown.',
          tone: 'warning',
        });
        return;
      case 'landed':
        this.finishVersion();
        this.toaster.show({
          message: `Version ${choice.number} is back. To undo it, choose another version in History.`,
          tone: 'success',
        });
        return;
      case 'stopped':
        // The screen's own notice says why: the trash, or a post no longer here.
        this.finishVersion();
        return;
      case 'unsaved':
        this.versionKey = null;
        this.refuseVersion(
          outcome.needsFixing
            ? "Your post has something to fix before it can be saved, so nothing was put back. It's marked on the page."
            : "Your latest changes aren't saved yet, so nothing was put back. Try again in a moment.",
          outcome.needsFixing,
        );
        return;
      case 'failed':
        if (outcome.problem.status === 401) {
          return;
        }
        if (!outcome.again) {
          this.versionKey = null;
        }
        this.refuseVersion(
          outcome.again
            ? "We couldn't reach PantryPress, so we don't know yet whether the version is back. Try again."
            : refusalWords(outcome.problem),
          !outcome.again,
        );
        return;
    }
  }

  /** Says why nothing was put back: in the question while it is open, else in a toast that stays. */
  private refuseVersion(message: string, final: boolean): void {
    if (this.closedEarly || this.confirming() === null) {
      this.closedEarly = false;
      this.toaster.show({ message, tone: 'danger' });
      return;
    }
    this.versionError.set(message);
    this.versionFinal.set(final);
  }

  /** The toast's Undo: puts back the version that holds the words the restore replaced. */
  private async undoVersion(kept: string): Promise<void> {
    if (this.restoringVersion()) {
      return;
    }
    this.versionKey = null;
    const outcome = await this.putBack(kept);
    this.versionKey = null;
    this.sync();
    if (outcome === null || outcome.kind === 'stopped') {
      return;
    }
    if (outcome.kind === 'restored' || outcome.kind === 'landed') {
      this.toaster.show({ message: 'Your post is back as it was.', tone: 'success' });
    } else if (outcome.kind === 'failed' && outcome.problem.status === 401) {
      // Signing in again is under way; there is nothing to add.
    } else {
      this.toaster.show({
        message:
          outcome.kind === 'unsaved'
            ? "That couldn't be undone yet: your latest changes aren't saved. Open History to choose the version you want."
            : "That couldn't be undone. Open History to choose the version you want.",
        tone: 'danger',
      });
    }
  }

  /** One attempt to put a version back, under the key kept for that request. Null when nothing could be asked. */
  private async putBack(revision: string): Promise<VersionRestore | null> {
    const autosave = this.autosave();
    if (autosave === null) {
      return null;
    }
    this.dismissUndo();
    this.restoringVersion.set(true);
    try {
      return await autosave.restoreVersion(revision, (version) => {
        if (this.versionKey?.id !== revision || this.versionKey.version !== version) {
          this.versionKey = { id: revision, version, key: `post-restore-${crypto.randomUUID()}` };
        }
        return this.versionKey.key;
      });
    } finally {
      this.restoringVersion.set(false);
    }
  }

  /** A final answer: the question and the drawer close, and the boxes show the post as it now stands. */
  private finishVersion(): void {
    this.versionKey = null;
    this.closedEarly = false;
    this.confirming.set(null);
    this.versionError.set(null);
    this.versionFinal.set(false);
    this.sync();
    // The question closes first and gives focus back to the drawer; the drawer closes after that close has run, and
    // gives it back to History. Closed together, each would hand focus to a page the other still holds inert.
    setTimeout(() => this.historyOpen.set(false));
  }

  private dismissUndo(): void {
    if (this.undoToast !== null) {
      this.toaster.dismiss(this.undoToast);
      this.undoToast = null;
    }
  }

  /** Adds a category or tag by name, and files the post under it. */
  protected async addWord(kind: PostTermKind): Promise<void> {
    const site = this.site();
    const control = kind === 'category' ? this.newCategory : this.newTag;
    const name = control.value.trim();
    if (site === null || this.adding() !== null) {
      return;
    }
    if (name === '') {
      this.addError.update((errors) => ({
        ...errors,
        [kind]: kind === 'category' ? 'Type the category.' : 'Type the tag.',
      }));
      return;
    }
    this.adding.set(kind);
    // A word the blog has already, by name, is chosen rather than made again.
    const list = kind === 'category' ? this.categories : this.tags;
    const chosen = kind === 'category' ? this.form.controls.categoryIds : this.form.controls.tagIds;
    const loaded = list();
    const existing =
      loaded.kind === 'ready'
        ? loaded.items.find(
            (item) => item.name.trim().toLocaleLowerCase() === name.toLocaleLowerCase(),
          )
        : undefined;
    if (existing !== undefined) {
      this.adding.set(null);
      control.setValue('');
      this.addError.update((errors) => ({ ...errors, [kind]: undefined }));
      if (!chosen.value.includes(existing.id)) {
        chosen.setValue([...chosen.value, existing.id]);
      }
      return;
    }
    // One key per word asked for, kept until a final answer, so a retry after a lost answer never makes it twice.
    if (this.termKeys[kind]?.name !== name) {
      this.termKeys[kind] = { name, key: `post-term-${crypto.randomUUID()}` };
    }
    const result = await this.posts.createTerm(site.slug, kind, name, this.termKeys[kind]!.key);
    this.adding.set(null);
    if (!result.ok) {
      const status = result.problem.status;
      const again =
        status === 0 ||
        status >= 500 ||
        status === 408 ||
        status === 429 ||
        (status === 409 && result.problem.code === 'idempotency-key-in-use');
      if (!again) {
        this.termKeys[kind] = undefined;
      }
      this.addError.update((errors) => ({
        ...errors,
        [kind]:
          result.problem.errors?.['name']?.[0] ??
          result.problem.errors?.['slug']?.[0] ??
          result.problem.title,
      }));
      return;
    }
    this.termKeys[kind] = undefined;
    this.addError.update((errors) => ({ ...errors, [kind]: undefined }));
    control.setValue('');
    const now = list();
    list.set({
      kind: 'ready',
      items: [...(now.kind === 'ready' ? now.items : []), result.value].sort((a, b) =>
        a.name.localeCompare(b.name),
      ),
    });
    chosen.setValue([...chosen.value, result.value.id]);
  }

  protected retryTerms(): void {
    void this.loadTerms();
  }

  /** The unsaved-changes guard's question (POST-003): true to leave. */
  async canLeave(): Promise<boolean> {
    const autosave = this.autosave();
    if (autosave === null || !autosave.hasEdits()) {
      return true;
    }
    // Only a save that can be sent is waited for: not while saving has stopped, nor for a post with no title yet.
    if (autosave.stop() === null && autosave.fields().title.trim() !== '') {
      autosave.saveNow();
      const until = Date.now() + LEAVE_WAIT_MS;
      while (autosave.hasEdits() && autosave.stop() === null && Date.now() < until) {
        await new Promise((resolve) => setTimeout(resolve, 100));
        if (autosave.view().state === 'failed') {
          break;
        }
      }
    }
    if (!autosave.hasEdits()) {
      return true;
    }
    this.leaveWords.set(leaveWordsFor(autosave));
    this.leaving.set(true);
    return new Promise((resolve) => (this.answerLeave = resolve));
  }

  protected answer(leave: boolean): void {
    this.leaving.set(false);
    const answer = this.answerLeave;
    this.answerLeave = null;
    answer?.(leave);
  }

  /** The leave question closed by Escape or its close button: stay. */
  protected leaveClosed(open: boolean): void {
    if (!open && this.answerLeave !== null) {
      this.answer(false);
    }
  }

  protected signedOut(problem: ApiProblem): void {
    void this.signIn(problem);
  }

  protected readonly list = computed(() => ['/dashboard/sites', this.site()?.slug ?? '', 'posts']);

  /** The form, as typed now, to the page and the autosave. */
  private edited(body?: BlockDocument): void {
    this.dismissUndo();
    // A summary and a search description are one line (the server refuses a line break): a pasted one becomes a space,
    // in the box, so what is saved is what is shown.
    for (const name of ['excerpt', 'metaDescription'] as const) {
      const control = this.form.controls[name];
      if (/[\r\n]/.test(control.value)) {
        control.setValue(control.value.replace(/\r\n?|\n/g, ' '), { emitEvent: false });
      }
    }
    const raw = this.form.getRawValue();
    const fields: PostFields = {
      ...raw,
      categoryIds: [...raw.categoryIds],
      tagIds: [...raw.tagIds],
      body: body ?? this.fields().body,
    };
    this.fields.set(fields);
    untracked(this.autosave)?.edit(fields);
  }

  private async decide(choice: (autosave: PostAutosave) => Promise<void>): Promise<void> {
    const autosave = this.autosave();
    if (autosave === null || this.deciding()) {
      return;
    }
    this.deciding.set(true);
    try {
      await choice(autosave);
    } finally {
      this.deciding.set(false);
    }
    this.sync();
  }

  private async open(id: string): Promise<void> {
    untracked(this.autosave)?.leave();
    this.historyOpen.set(false);
    this.publishOpen.set(false);
    this.historySelection.set(null);
    const site = this.site();
    if (site === null) {
      return;
    }
    const account = this.sessions.session()?.accountId;
    if (!account) {
      // Drafts are filed by account; with none known, nothing may be kept or read.
      await this.signIn({ status: 401, code: 'session-ended', title: 'Sign in again.' });
      return;
    }
    const autosave = new PostAutosave(
      {
        posts: this.posts,
        drafts: this.drafts,
        newKey: () => `post-save-${crypto.randomUUID()}`,
        signedOut: (problem) => void this.signIn(problem),
        created: (post) => this.created(post),
      },
      account,
      site.slug,
    );
    this.resumed.set(false);

    if (id === NEW_POST) {
      this.resumed.set(autosave.startNew());
      this.autosave.set(autosave);
      this.loading.set({ kind: 'ready' });
      this.sync();
      return;
    }

    this.autosave.set(null);
    this.loading.set({ kind: 'loading' });
    const result = await this.posts.get(site.slug, id);
    if (!result.ok) {
      if (result.problem.status === 401) {
        await this.signIn(result.problem);
      } else if (
        result.problem.code === POST_NOT_FOUND_CODE ||
        result.problem.code === 'not-found' ||
        result.problem.code === 'site-not-found'
      ) {
        this.drafts.remove(account, site.slug, id);
        this.loading.set({ kind: 'gone' });
      } else {
        this.loading.set({ kind: 'failed', problem: result.problem });
      }
      return;
    }
    autosave.startWith(result.value);
    // Just read: a time already well past was missed. One still to come is asked about again when it has passed.
    this.now.set(Date.now());
    this.missedRead.set(
      isMissed(result.value, this.now()) ? result.value.id + ' ' + result.value.scheduledAt : null,
    );
    this.autosave.set(autosave);
    this.loading.set({ kind: 'ready' });
    this.sync();
  }

  private created(post: PostDetail): void {
    this.resumed.set(false);
    const slug = this.site()?.slug;
    // The address the server made shows in its box, unless one is being typed; the writer it settled on fills the
    // picker, which this is the first moment the screen can show (PP5.20).
    const fields = this.autosave()?.fields();
    if (fields !== undefined) {
      if (this.form.controls.slug.value.trim() === '') {
        this.form.controls.slug.setValue(fields.slug, { emitEvent: false });
      }
      this.form.controls.authorId.setValue(fields.authorId, { emitEvent: false });
      this.fields.set(fields);
    }
    if (slug !== undefined) {
      void this.router.navigate(['/dashboard/sites', slug, 'posts', post.id], {
        replaceUrl: true,
        state: SAME_SCREEN_STATE,
      });
    }
  }

  /** Puts the autosave's form in the boxes - after a load or a decision - without counting it as an edit. */
  private sync(): void {
    const autosave = this.autosave();
    if (autosave === null) {
      return;
    }
    const fields = autosave.fields();
    this.form.setValue(
      {
        title: fields.title,
        slug: fields.slug,
        excerpt: fields.excerpt,
        authorId: fields.authorId,
        seoTitle: fields.seoTitle,
        metaDescription: fields.metaDescription,
        canonicalUrl: fields.canonicalUrl,
        featuredImage: fields.featuredImage,
        pinnableImage: fields.pinnableImage,
        categoryIds: [...fields.categoryIds],
        tagIds: [...fields.tagIds],
      },
      { emitEvent: false },
    );
    this.fields.set(fields);
    this.body.set(fields.body);
    this.lock(this.locked());
  }

  /** What cannot be saved cannot be chosen: the chips and the byline picker have no readonly of their own. */
  private lock(locked: boolean): void {
    for (const control of [
      this.form.controls.categoryIds,
      this.form.controls.tagIds,
      this.form.controls.authorId,
      this.form.controls.featuredImage,
      this.form.controls.pinnableImage,
    ]) {
      if (locked && control.enabled) {
        control.disable({ emitEvent: false });
      } else if (!locked && control.disabled) {
        control.enable({ emitEvent: false });
      }
    }
  }

  private async loadTerms(): Promise<void> {
    const site = this.site();
    if (site === null) {
      return;
    }
    this.categories.set({ kind: 'loading' });
    this.tags.set({ kind: 'loading' });
    const [categories, tags] = await Promise.all([
      this.posts.allTerms(site.slug, 'category'),
      this.posts.allTerms(site.slug, 'tag'),
    ]);
    for (const [result, target] of [
      [categories, this.categories],
      [tags, this.tags],
    ] as const) {
      if (result.ok) {
        target.set({ kind: 'ready', items: result.value });
      } else if (result.problem.status === 401) {
        await this.signIn(result.problem);
        return;
      } else {
        target.set({ kind: 'failed' });
      }
    }
  }

  /**
   * Everyone the blog's posts may be by (PP5.19), page after page. A failure is said beside the picker, which still
   * offers the caller and whoever the post is by, so the byline can be set without the list.
   */
  private async loadWriters(): Promise<void> {
    const site = this.site();
    if (site === null) {
      return;
    }
    this.writers.set({ kind: 'loading' });
    const result = await this.posts.allPostAuthors(site.slug);
    if (site.slug !== this.site()?.slug) {
      return;
    }
    if (result.ok) {
      this.writers.set({ kind: 'ready', items: result.value });
    } else if (result.problem.status === 401) {
      await this.signIn(result.problem);
    } else {
      this.writers.set({ kind: 'failed' });
    }
  }

  protected retryWriters(): void {
    void this.loadWriters();
  }

  /**
   * A list's chips: the site's words, plus any the post is filed under that the list does not hold (named as the post
   * names them), so a word is never dropped from a post because the list could not be read.
   */
  private options(terms: Terms, filed: readonly PostTermRef[]): readonly PpChipOption<string>[] {
    const items = terms.kind === 'ready' ? terms.items : [];
    const known = new Set(items.map((term) => term.id));
    return [...items, ...filed.filter((term) => !known.has(term.id))].map((term) => ({
      value: term.id,
      label: term.name,
    }));
  }

  private async signIn(problem: ApiProblem): Promise<void> {
    await this.router.navigateByUrl(signInFor(this.router, this.router.url, problem));
  }
}
