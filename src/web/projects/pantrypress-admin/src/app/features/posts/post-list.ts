import { NgTemplateOutlet } from '@angular/common';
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
import { Title } from '@angular/platform-browser';
import { ActivatedRoute, ParamMap, Router, RouterLink } from '@angular/router';
import {
  PpButton,
  PpDialog,
  PpEmptyState,
  PpList,
  type PpListStatus,
  PpNotice,
  PpPageHeader,
  type PpPageTurn,
  PpSearchField,
  PpStatusPill,
  PpTab,
  PpTabs,
  PpToaster,
  type PpToastOptions,
} from '@pantrypress/ui';
import type { ApiProblem } from '../../core/api/api-problem';
import { POST_SLUG_TAKEN_CODE, PostsClient, type PostSummary } from '../../core/posts/posts-client';
import { signInFor } from '../../core/session/session-guards';
import { DashboardSites } from '../dashboard/dashboard-sites';
import { isMissed, statusPill } from './publish/publish-panel-state';

/**
 * Which posts the list shows: every post, a reviewer's queue of those waiting for review (PP5.17, PP5.18), or the trash
 * (PP5.22).
 */
export type PostListTab = 'all' | 'review' | 'trash';

/** What the address asks the list for (PP5.22). An empty search means every post of the tab. */
export interface PostListFilters {
  readonly tab: PostListTab;
  readonly search: string;
}

/** The address's query, read the one way the screen reads it. Anything else in it is ignored. */
export function readPostFilters(params: ParamMap): PostListFilters {
  const tab: PostListTab =
    params.get('deleted') === 'true'
      ? 'trash'
      : params.get('review') === 'submitted'
        ? 'review'
        : 'all';
  return { tab, search: params.get('q') ?? '' };
}

/** What a delete or a put-back left to say, once any question it was answered from has closed. */
type Settled = { readonly toast: PpToastOptions; readonly left: boolean } | null;

/** What the person is being asked about a post, and what saying yes would do. */
type Question =
  /** Move it to the trash. */
  | { readonly kind: 'delete'; readonly post: PostSummary }
  /** It cannot go to the trash yet: readers see it, or are about to. */
  | { readonly kind: 'take-down'; readonly post: PostSummary }
  /** Its own address is taken, so putting it back means taking a nearby one (PP5.21). */
  | { readonly kind: 'taken'; readonly post: PostSummary };

/**
 * What a refusal says at its fields, as one sentence, or null when it named none. A validation failure's own title is
 * the same words whatever was wrong (`Error.Validation`), so the field's sentence is the only one worth reading out.
 */
function fieldMessages(problem: ApiProblem): string | null {
  const said = Object.values(problem.errors ?? {}).flat();
  return said.length > 0 ? said.join(' ') : null;
}

/** What a post readers see, or are about to, has to be done with before it is deleted (PP5.14, PP5.16). */
const TAKE_DOWN: Readonly<Record<string, string>> = {
  scheduled: 'This post is set to publish later. Cancel its time in the post, then delete it.',
  published: 'Readers can see this post. Take it down in the post, then delete it.',
  publishing: 'This post is on its way to your readers. Take it down in the post, then delete it.',
};

/**
 * The site's posts (PP5.11, PP5.18, PP5.22): the way into the post editor, most recently edited first, a page at a time,
 * with New post as the one primary action. An Author sees only their own posts, because the API answers only those
 * (SITE-010).
 *
 * - **All posts**, and for an Editor or Owner **Waiting for review** (`?review=submitted`): the posts Authors submitted,
 *   which they approve or send back from each post's Publish panel. An Author has no queue, so the tab is not offered.
 * - **Trash** (`?deleted=true`): posts moved there, which go back with Put back. The trash is never emptied, and a post
 *   whose address another post took while it was in there goes back at a nearby address instead (PP5.21).
 * - Searching by title (`?q=`) is the server's (PP5.6), so it finds what the blog holds rather than the page in view.
 * - The address holds the tab and the search, so Back and a reload keep them; the page is not in it, because a cursor
 *   lives only as long as the list it came from, and no cursor crosses lists (PP5.18).
 */
@Component({
  selector: 'ppa-post-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    NgTemplateOutlet,
    PpButton,
    PpDialog,
    PpEmptyState,
    PpList,
    PpNotice,
    PpPageHeader,
    PpSearchField,
    PpStatusPill,
    PpTab,
    PpTabs,
    RouterLink,
  ],
  templateUrl: './post-list.html',
  styleUrl: './post-list.css',
})
export class PostList {
  private readonly posts = inject(PostsClient);
  private readonly sites = inject(DashboardSites);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly toaster = inject(PpToaster);
  private readonly listRegion = viewChild(PpList, { read: ElementRef });

  /** When the list was read: a post set for a time well before it was missed. */
  private readonly readAt = signal(0);
  protected readonly status = signal<PpListStatus>('loading');
  protected readonly items = signal<readonly PostSummary[]>([]);
  protected readonly nextCursor = signal<string | null>(null);
  /** The cursor each page was asked with; the first page has none. */
  protected readonly cursors = signal<readonly (string | null)[]>([null]);
  /** The field errors of a search the API refused, in its words; null when it took it. */
  protected readonly refusal = signal<readonly string[] | null>(null);
  /** The post being deleted or put back, if any. */
  protected readonly working = signal<string | null>(null);
  protected readonly asking = signal<Question | null>(null);
  protected readonly answering = signal(false);
  private asked = 0;
  /** The Undo toast in view, so it never outlives the thing it would undo. */
  private undoToast: number | null = null;

  protected readonly filters = signal<PostListFilters>(
    readPostFilters(this.route.snapshot.queryParamMap),
  );
  protected readonly searchText = signal(this.filters().search);

  private readonly site = computed(() => {
    const current = this.sites.current();
    return current.kind === 'ready' ? current.site : null;
  });
  /** Only an Editor or Owner reviews posts, so only they have a queue - or see who a post is by. */
  protected readonly reviewer = computed(() => {
    const role = this.site()?.role;
    return role === 'owner' || role === 'editor';
  });
  /** An Author has no queue whatever the address says (PP5.18). */
  protected readonly tab = computed<PostListTab>(() => {
    const asked = this.filters().tab;
    return asked === 'review' && !this.reviewer() ? 'all' : asked;
  });
  protected readonly searching = computed(() => this.filters().search.trim() !== '');

  /** What the page says it is holding, which is not the same thing on every tab. */
  protected readonly described = computed(() => {
    switch (this.tab()) {
      case 'review':
        return 'Posts your writers have submitted, most recently edited first.';
      case 'trash':
        return 'Posts you have deleted. Every word is kept, and you can put them back.';
      default:
        return 'Your posts, most recently edited first.';
    }
  });

  /**
   * What clearing a refused or fruitless search is called: named after what it does, so it is never the search field's
   * own "Clear search" under another name, and it says which list is coming back.
   */
  protected readonly showAllWords = computed(() =>
    this.tab() === 'trash' ? 'Show everything in the trash' : 'Show all posts',
  );

  /**
   * A reload after deleting or putting back says nothing of its own: the toast says what happened, and the one announcer
   * keeps only the latest words, so a count would talk over it and its Undo (4.1.3).
   */
  private readonly quiet = signal(false);

  protected readonly resultsText = computed(() => {
    if (this.status() !== 'ready' || this.refusal() !== null || this.quiet()) {
      return undefined;
    }
    const count = this.items().length;
    if (count === 0) {
      return this.searching() ? 'No posts match' : 'No posts';
    }
    const words = `${count} ${count === 1 ? 'post' : 'posts'}`;
    const page = this.cursors().length;
    return page > 1 ? `Page ${page}, ${words}` : words;
  });

  constructor() {
    const title = inject(Title);
    effect(() => {
      const site = this.site();
      title.setTitle(site ? `Posts - ${site.name} - PantryPress` : 'Posts - PantryPress');
    });

    const subscription = this.route.queryParamMap.subscribe((params) => {
      const next = readPostFilters(params);
      const current = untracked(this.filters);
      const changed = next.tab !== current.tab || next.search !== current.search;
      this.filters.set(next);
      this.searchText.set(next.search);
      if (changed || untracked(this.status) === 'loading') {
        // Another list: nothing of the one before is shown as this one's, and none of its cursors is sent with it -
        // dropped here rather than when a page lands, so a list whose first read failed is tried again from its start
        // (PP5.18).
        untracked(() => {
          this.cursors.set([null]);
          this.nextCursor.set(null);
          this.items.set([]);
          void this.load([null]);
        });
      }
    });
    inject(DestroyRef).onDestroy(() => subscription.unsubscribe());
  }

  protected link(id: string): string[] {
    return ['/dashboard/sites', this.site()?.slug ?? '', 'posts', id];
  }

  protected pill(post: PostSummary) {
    return statusPill(post.status, isMissed(post, this.readAt()));
  }

  /** Who a post is by, for an Editor or Owner: an Author's posts are all their own, so it would say nothing to them. */
  protected writer(post: PostSummary): string | null {
    return this.reviewer() ? post.authorName : null;
  }

  protected chooseTab(key: string | undefined): void {
    void this.navigate({
      deleted: key === 'trash' ? 'true' : null,
      review: key === 'review' ? 'submitted' : null,
    });
  }

  protected search(text: string): void {
    void this.navigate({ q: text.trim() === '' ? null : text });
  }

  /** Clears the search, keeping the tab. The button that asked goes away with it, so focus waits on the list. */
  protected clear(): void {
    this.focusList();
    void this.navigate({ q: null });
  }

  protected edited(at: string): string {
    try {
      return new Intl.DateTimeFormat(this.site()?.locale || undefined, {
        dateStyle: 'medium',
        timeZone: this.site()?.timeZone || undefined,
      }).format(new Date(at));
    } catch {
      return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium' }).format(new Date(at));
    }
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

  /** Whether the post can go to the trash now: only one no reader sees (PP5.14). */
  protected deletable(post: PostSummary): boolean {
    return post.status === 'draft' || post.status === 'unpublished';
  }

  /** Asks before deleting, because the question is the person's; what it asks depends on where the post stands. */
  protected askToDelete(post: PostSummary): void {
    this.asking.set({ kind: this.deletable(post) ? 'delete' : 'take-down', post });
  }

  /** What the question in view says, in its heading and its words; empty while nothing is being asked. */
  protected readonly askedHeading = computed(() => {
    switch (this.asking()?.kind) {
      case 'delete':
        return 'Move this post to the trash?';
      case 'take-down':
        return 'Take this post down first';
      case 'taken':
        return 'Put it back at another address?';
      default:
        return '';
    }
  });

  protected readonly askedWords = computed(() => {
    const question = this.asking();
    switch (question?.kind) {
      case 'delete':
        return (
          'Its words, its history, and the categories and tags it carries are all kept, and you can put it back from ' +
          'the trash. Readers see nothing of it while it is in there.'
        );
      case 'take-down':
        return isMissed(question.post, this.readAt())
          ? 'Its time has passed and nothing was published. Cancel its time in the post, then delete it.'
          : (TAKE_DOWN[question.post.status] ?? TAKE_DOWN['published']);
      case 'taken':
        return (
          "This post's web address isn't free any more. It can go back at a nearby address instead, and you can " +
          'change that in the post afterwards.'
        );
      default:
        return '';
    }
  });

  protected closeQuestion(open: boolean): void {
    if (!open && !this.answering()) {
      this.asking.set(null);
    }
  }

  /** The one action of the question in view: delete it, or put it back at an address the server settles (PP5.21). */
  protected async answer(): Promise<void> {
    const question = this.asking();
    const slug = this.site()?.slug ?? null;
    if (question === null || slug === null || this.answering()) {
      return;
    }
    this.answering.set(true);
    let settled: Settled = null;
    try {
      settled =
        question.kind === 'delete'
          ? await this.remove(slug, question.post)
          : await this.putBack(slug, question.post, { derive: true });
    } finally {
      this.answering.set(false);
    }
    this.asking.set(null);
    // The question closes first, and what it did is said after that close has run: while a modal is open the page
    // behind it is inert, so neither the toast's own words nor a move of focus would land.
    setTimeout(() => this.finish(settled));
  }

  /**
   * Put back, asking for nothing: its own address, which it keeps unless it has gone since (PP5.21). No question was
   * open, so what it did is said at once - unless it is the question about another address, which takes it from here.
   */
  protected async askToPutBack(post: PostSummary): Promise<void> {
    const slug = this.site()?.slug ?? null;
    if (slug === null || this.working() !== null) {
      return;
    }
    this.finish(await this.putBack(slug, post));
  }

  private async remove(slug: string, post: PostSummary): Promise<Settled> {
    if (this.working() !== null) {
      return null;
    }
    this.dismissUndo();
    this.working.set(post.id);
    const result = await this.posts.delete(slug, post.id, this.key('delete'));
    this.working.set(null);
    if (!result.ok) {
      if (await this.signedOut(result.problem)) {
        return null;
      }
      // A post published or scheduled in another tab since this list was read says what to do, in the API's words.
      await this.load(this.cursors(), true);
      return { toast: { message: result.problem.title, tone: 'danger' }, left: false };
    }
    await this.load(this.cursors(), true);
    return {
      toast: {
        message: `“${post.title}” is in the trash.`,
        tone: 'success',
        action: { label: 'Undo', run: () => void this.undo(slug, post) },
      },
      // The row has gone from this list; focus waits on the list, never on a button that is no longer there.
      left: true,
    };
  }

  /** The Undo of a delete: the same put-back the Trash tab makes, said once it has answered. */
  private async undo(slug: string, post: PostSummary): Promise<void> {
    this.finish(await this.putBack(slug, post));
  }

  /** Says what a delete or a put-back did, once any question it was answered from has closed. */
  private finish(settled: Settled): void {
    if (settled === null) {
      return;
    }
    const id = this.toaster.show(settled.toast);
    if (settled.toast.action !== undefined) {
      this.undoToast = id;
    }
    if (settled.left) {
      this.focusList();
    }
  }

  /** An Undo that has been overtaken says nothing: the toast goes before the next delete or put-back is asked for. */
  private dismissUndo(): void {
    if (this.undoToast !== null) {
      this.toaster.dismiss(this.undoToast);
      this.undoToast = null;
    }
  }

  /**
   * Puts the post back, asking for the address `address` says and reading every answer the one way: the Undo of a delete
   * is the same request as the Trash tab's own, so one refusal gets one answer wherever it was pressed.
   */
  private async putBack(
    slug: string,
    post: PostSummary,
    address?: { readonly derive: true },
  ): Promise<Settled> {
    this.dismissUndo();
    this.working.set(post.id);
    const result = await this.posts.restore(
      slug,
      post.id,
      this.key('restore'),
      ...(address === undefined ? [] : ([address] as const)),
    );
    this.working.set(null);
    if (!result.ok) {
      if (await this.signedOut(result.problem)) {
        return null;
      }
      if (result.problem.code === POST_SLUG_TAKEN_CODE) {
        // Its address has gone since. Nothing in the trash is edited, so the way on is another address, which the
        // person is asked about (PP5.21) - from the Trash tab and from a delete's Undo alike.
        this.asking.set({ kind: 'taken', post });
        return null;
      }
      // A put-back we asked the server to settle refuses at `slug`, not with a code: every address along the post's own
      // is taken too, and the sentence that says so is the field's (PP5.21). Its title says nothing on its own.
      await this.load(this.cursors(), true);
      return {
        toast: { message: fieldMessages(result.problem) ?? result.problem.title, tone: 'danger' },
        left: false,
      };
    }
    // A put-back that settled another address says where the post is now, because its address changed.
    const moved = address !== undefined && result.value.slug !== post.slug;
    await this.load(this.cursors(), true);
    return {
      toast: {
        message: moved
          ? `“${post.title}” is back, at /${result.value.slug}/.`
          : `“${post.title}” is back in your posts.`,
        tone: 'success',
      },
      left: true,
    };
  }

  /** One key per press: a retry of this press sends it again, and a new press is a new key (PP1.9). */
  private key(action: 'delete' | 'restore'): string {
    return `post-${action}-${crypto.randomUUID()}`;
  }

  private async load(cursors: readonly (string | null)[], quiet = false): Promise<void> {
    const site = this.site();
    if (site === null) {
      return;
    }
    // The newest ask wins: a tab chosen while a page is on its way never shows the other tab's posts.
    const ask = ++this.asked;
    this.quiet.set(quiet);
    this.status.set('loading');
    const filters = this.filters();
    const cursor = cursors[cursors.length - 1];
    const result = await this.posts.list(site.slug, {
      ...(cursor === null ? {} : { cursor }),
      ...(this.tab() === 'review' ? { review: 'submitted' as const } : {}),
      ...(this.tab() === 'trash' ? { deleted: true } : {}),
      // Only a search that was asked for is sent, so a list of everything asks for exactly that.
      ...(filters.search === '' ? {} : { search: filters.search }),
    });
    if (ask !== this.asked) {
      return;
    }
    if (result.ok) {
      // A page past the first that has emptied - its last post deleted or put back - steps back a page, so the screen
      // never says the whole list is empty beside a Previous button.
      if (result.value.items.length === 0 && cursors.length > 1) {
        await this.load(cursors.slice(0, -1), quiet);
        return;
      }
      this.refusal.set(null);
      this.cursors.set(cursors);
      this.readAt.set(Date.now());
      this.items.set(result.value.items);
      this.nextCursor.set(result.value.nextCursor);
      this.status.set('ready');
      return;
    }
    if (result.problem.status === 400 && result.problem.errors !== undefined) {
      // A search the API would not take - an address edited by hand, or one too long - says why, in its own words, and
      // offers to clear it. A cursor it refused means the list moved on: start again from page one.
      if (cursor !== null && Object.keys(result.problem.errors).includes('cursor')) {
        await this.load([null]);
        return;
      }
      this.refusal.set(Object.values(result.problem.errors).flat());
      this.items.set([]);
      this.nextCursor.set(null);
      this.cursors.set([null]);
      this.status.set('ready');
      return;
    }
    if (!(await this.signedOut(result.problem))) {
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

  private focusList(): void {
    this.listRegion()?.nativeElement.focus();
  }

  private async signedOut(problem: ApiProblem): Promise<boolean> {
    if (problem.status !== 401) {
      return false;
    }
    await this.router.navigateByUrl(signInFor(this.router, this.router.url, problem));
    return true;
  }
}
