import { DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  signal,
  untracked,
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
  PpEmptyState,
  PpField,
  PpNotice,
  PpPageHeader,
  PpProgress,
  PpSaveStatus,
  PpTextarea,
  PpTextField,
  PpToaster,
} from '@pantrypress/ui';
import type { ApiProblem } from '../../core/api/api-problem';
import { SAME_SCREEN_STATE } from '../../core/navigation/same-screen';
import type { BlockDocument } from '../../core/posts/block-document';
import { PostDrafts } from '../../core/posts/post-drafts';
import {
  POST_NOT_FOUND_CODE,
  type PostDetail,
  type PostTerm,
  type PostTermKind,
  type PostTermRef,
  PostsClient,
} from '../../core/posts/posts-client';
import { SessionClient } from '../../core/session/session-client';
import { signInFor } from '../../core/session/session-guards';
import { DashboardSites } from '../dashboard/dashboard-sites';
import { BlockEditor } from './editor/block-editor';
import { PostAutosave } from './post-autosave';
import { EMPTY_FIELDS, type PostField, type PostFields, POST_LIMITS } from './post-form';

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
    PpEmptyState,
    PpField,
    PpNotice,
    PpPageHeader,
    PpProgress,
    PpSaveStatus,
    PpTextarea,
    PpTextField,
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

  protected readonly limits = POST_LIMITS;
  protected readonly maxTermName = MAX_TERM_NAME;

  protected readonly site = computed(() => {
    const current = this.sites.current();
    return current.kind === 'ready' ? current.site : null;
  });
  /** Only an Editor or Owner adds a category or tag (PP5.5); every member files a post under them. */
  protected readonly canAddWords = computed(() => {
    const role = this.site()?.role;
    return role === 'owner' || role === 'editor';
  });

  protected readonly loading = signal<Loading>({ kind: 'loading' });
  protected readonly autosave = signal<PostAutosave | null>(null);
  protected readonly resumed = signal(false);
  protected readonly deciding = signal(false);
  protected readonly restoring = signal(false);
  protected readonly categories = signal<Terms>({ kind: 'loading' });
  protected readonly tags = signal<Terms>({ kind: 'loading' });
  protected readonly adding = signal<PostTermKind | null>(null);
  protected readonly addError = signal<Partial<Record<PostTermKind, string>>>({});
  protected readonly leaving = signal(false);
  /** What the leave question says: true for where saving stands. */
  protected readonly leaveWords = signal<string>(LEAVE_WORDS.waiting);
  /** "First published somewhere else?": opened by the person, by an address there, or by an error; closed only by them. */
  protected readonly moreOpen = signal(false);
  private answerLeave: ((leave: boolean) => void) | null = null;
  private readonly termKeys: Partial<Record<PostTermKind, { name: string; key: string }>> = {};

  protected readonly form = new FormGroup({
    title: new FormControl('', { nonNullable: true }),
    slug: new FormControl('', { nonNullable: true }),
    excerpt: new FormControl('', { nonNullable: true }),
    seoTitle: new FormControl('', { nonNullable: true }),
    metaDescription: new FormControl('', { nonNullable: true }),
    canonicalUrl: new FormControl('', { nonNullable: true }),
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
  protected readonly locked = computed(() => this.stop() === 'deleted' || this.stop() === 'gone');
  protected readonly hasEdits = computed(() => this.autosave()?.hasEdits() ?? false);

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

  protected readonly byline = computed(() => {
    const base = this.base();
    const me = this.sessions.session()?.accountId ?? null;
    if (base === null || base.authorId === me) {
      return 'Written by you.';
    }
    return base.authorId === null
      ? 'No one is named as its writer yet.'
      : 'Written by another member of this blog.';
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

    inject(DestroyRef).onDestroy(() => {
      edits.unsubscribe();
      params.unsubscribe();
      view?.removeEventListener('online', online);
      view?.removeEventListener('beforeunload', unload);
      untracked(this.autosave)?.leave();
      this.answerLeave?.(true);
    });

    // What cannot be saved cannot be changed: boxes go read-only in the template, the chips are disabled.
    effect(() => {
      const locked = this.locked();
      untracked(() => this.lock(locked));
    });

    effect(() => {
      if (this.site() !== null) {
        untracked(() => void this.loadTerms());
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

  protected async restore(): Promise<void> {
    const autosave = this.autosave();
    if (autosave === null || this.restoring()) {
      return;
    }
    this.restoring.set(true);
    try {
      await autosave.restore();
    } finally {
      this.restoring.set(false);
    }
    this.sync();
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
    this.autosave.set(autosave);
    this.loading.set({ kind: 'ready' });
    this.sync();
  }

  private created(post: PostDetail): void {
    this.resumed.set(false);
    const slug = this.site()?.slug;
    // The address the server made shows in its box, unless one is being typed.
    const fields = this.autosave()?.fields();
    if (fields !== undefined && this.form.controls.slug.value.trim() === '') {
      this.form.controls.slug.setValue(fields.slug, { emitEvent: false });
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
        seoTitle: fields.seoTitle,
        metaDescription: fields.metaDescription,
        canonicalUrl: fields.canonicalUrl,
        categoryIds: [...fields.categoryIds],
        tagIds: [...fields.tagIds],
      },
      { emitEvent: false },
    );
    this.fields.set(fields);
    this.body.set(fields.body);
    this.lock(this.locked());
  }

  private lock(locked: boolean): void {
    for (const chip of [this.form.controls.categoryIds, this.form.controls.tagIds]) {
      if (locked && chip.enabled) {
        chip.disable({ emitEvent: false });
      } else if (!locked && chip.disabled) {
        chip.enable({ emitEvent: false });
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
