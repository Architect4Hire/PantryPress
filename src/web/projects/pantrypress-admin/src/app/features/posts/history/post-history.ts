import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  input,
  OnInit,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { PpButton, PpNotice, PpProgress, PpStatusPill, PpToaster } from '@pantrypress/ui';
import type { ApiProblem } from '../../../core/api/api-problem';
import {
  POST_NOT_FOUND_CODE,
  POST_REVISION_NOT_FOUND_CODE,
  type PostRevisionComparison,
  type PostRevisionSummary,
  PostsClient,
} from '../../../core/posts/posts-client';
import { BlockPreview } from './block-preview';
import {
  blockKind,
  changedFields,
  changeRows,
  FIELD_LABELS,
  formattingOnly,
  kindChange,
  nothingToRestore,
  previewOf,
  unchangedSummary,
  whenKept,
} from './revision-changes';

type Listing =
  | { readonly kind: 'loading' }
  | { readonly kind: 'failed'; readonly busy: boolean }
  | { readonly kind: 'gone' }
  | {
      readonly kind: 'ready';
      readonly items: readonly PostRevisionSummary[];
      readonly nextCursor: string | null;
      readonly more: 'idle' | 'loading' | 'failed';
    };

type Comparing =
  | { readonly kind: 'loading' }
  | { readonly kind: 'failed'; readonly busy: boolean }
  | { readonly kind: 'gone' }
  | { readonly kind: 'ready'; readonly comparison: PostRevisionComparison };

/** A version the person has open, compared with the post as it is now. */
export interface VersionChoice {
  readonly id: string;
  readonly number: number;
  /** When it was kept, in the words the list showed it with. */
  readonly when: string;
  /** It says what the post says now (its address aside), so there is nothing to put back. */
  readonly same: boolean;
}

/**
 * A post's history (POST-003, PP5.12), drawn inside the editor's History drawer: the versions kept as the post was
 * written, newest first, and for the one chosen what differs from the post as it is now. The step's one action, "Use
 * this version", is the screen's, in the drawer's footer where it stays in sight: this tells the screen which version is
 * open (`selection`), and the screen asks, then does it. Every word is read from the API; nothing here decides who may
 * see what (SITE-010 is the server's).
 */
@Component({
  selector: 'ppa-post-history',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [BlockPreview, PpButton, PpNotice, PpProgress, PpStatusPill],
  templateUrl: './post-history.html',
  styleUrl: './post-history.css',
})
export class PostHistory implements OnInit {
  private readonly posts = inject(PostsClient);
  private readonly toaster = inject(PpToaster);
  private readonly injector = inject(Injector);
  private readonly host: HTMLElement = inject(ElementRef<HTMLElement>).nativeElement;

  readonly siteSlug = input.required<string>();
  readonly postId = input.required<string>();

  /** The version open and compared, or null while none is: the screen offers "Use this version" for it. */
  readonly selection = output<VersionChoice | null>();
  /** The session ended: the screen sends the person to sign in. */
  readonly signedOut = output<ApiProblem>();

  protected readonly listing = signal<Listing>({ kind: 'loading' });
  protected readonly chosen = signal<PostRevisionSummary | null>(null);
  protected readonly comparing = signal<Comparing>({ kind: 'loading' });

  protected readonly labels = FIELD_LABELS;
  protected readonly blockKind = blockKind;
  protected readonly kindChange = kindChange;
  protected readonly formattingOnly = formattingOnly;
  protected readonly previewOf = previewOf;
  protected readonly unchangedSummary = unchangedSummary;

  private readonly comparisonHeading = viewChild<ElementRef<HTMLElement>>('comparisonHeading');
  private readonly listHeading = viewChild<ElementRef<HTMLElement>>('listHeading');
  private returnTo: string | null = null;

  protected readonly fields = computed(() => {
    const state = this.comparing();
    return state.kind === 'ready' ? changedFields(state.comparison) : [];
  });
  protected readonly rows = computed(() => {
    const state = this.comparing();
    return state.kind === 'ready' ? changeRows(state.comparison.blocks) : [];
  });
  /** The comparison was refused for asking too often (429): wait, rather than check the connection. */
  protected readonly busy = computed(() => {
    const state = this.comparing();
    return state.kind === 'failed' && state.busy;
  });
  /** The list was refused for asking too often (429). */
  protected readonly listBusy = computed(() => {
    const state = this.listing();
    return state.kind === 'failed' && state.busy;
  });
  /** Nothing would change: the version says what the post says, its address aside. */
  protected readonly same = computed(() => {
    const state = this.comparing();
    return state.kind === 'ready' && nothingToRestore(state.comparison);
  });

  ngOnInit(): void {
    void this.load();
  }

  protected when(at: string): string {
    return whenKept(at);
  }

  protected async load(): Promise<void> {
    this.listing.set({ kind: 'loading' });
    const result = await this.posts.history(this.siteSlug(), this.postId());
    if (result.ok) {
      this.listing.set({
        kind: 'ready',
        items: result.value.items,
        nextCursor: result.value.nextCursor,
        more: 'idle',
      });
      return;
    }
    this.problem(result.problem, () =>
      this.listing.set({ kind: 'failed', busy: result.problem.status === 429 }),
    );
  }

  protected async loadMore(): Promise<void> {
    const state = this.listing();
    if (state.kind !== 'ready' || state.nextCursor === null || state.more === 'loading') {
      return;
    }
    this.listing.set({ ...state, more: 'loading' });
    const result = await this.posts.history(this.siteSlug(), this.postId(), state.nextCursor);
    const now = this.listing();
    if (now.kind !== 'ready') {
      return;
    }
    if (result.ok) {
      // A version kept while the list was open goes to the top, never into the middle, so nothing is shown twice.
      const known = new Set(now.items.map((item) => item.id));
      const added = result.value.items.filter((item) => !known.has(item.id));
      this.listing.set({
        kind: 'ready',
        items: [...now.items, ...added],
        nextCursor: result.value.nextCursor,
        more: 'idle',
      });
      // The button pressed may be gone with the last page: focus goes to the first version it brought, and the count is
      // said, as a list's own paging does.
      if (added.length > 0) {
        this.toaster.announce(
          added.length === 1 ? '1 older version shown' : `${added.length} older versions shown`,
        );
        this.focusAfterRender(() => this.versionButton(added[0].id));
      }
      return;
    }
    this.problem(result.problem, () => this.listing.set({ ...now, more: 'failed' }));
  }

  /** Opens one version's comparison with the post as it is now, and takes focus to its heading. */
  protected async choose(version: PostRevisionSummary): Promise<void> {
    this.returnTo = version.id;
    this.chosen.set(version);
    this.focusAfterRender(() => this.comparisonHeading()?.nativeElement);
    await this.compare(version);
  }

  protected async retryCompare(): Promise<void> {
    const version = this.chosen();
    if (version !== null) {
      await this.compare(version);
    }
  }

  /** Back to the list, with focus on the version that was open. */
  protected back(): void {
    this.chosen.set(null);
    this.selection.emit(null);
    const id = this.returnTo;
    this.focusAfterRender(
      () => (id === null ? null : this.versionButton(id)) ?? this.listHeading()?.nativeElement,
    );
  }

  private async compare(version: PostRevisionSummary): Promise<void> {
    this.comparing.set({ kind: 'loading' });
    this.selection.emit(null);
    const result = await this.posts.compare(this.siteSlug(), this.postId(), version.id, null);
    // An answer for a version no longer open is dropped: the person has moved on.
    if (this.chosen()?.id !== version.id) {
      return;
    }
    if (result.ok) {
      this.comparing.set({ kind: 'ready', comparison: result.value });
      const same = nothingToRestore(result.value);
      const differences =
        changedFields(result.value).filter((field) => field.field !== 'slug').length +
        changeRows(result.value.blocks).filter((row) => row.kind !== 'unchanged').length;
      this.toaster.announce(
        same
          ? 'No differences.'
          : differences === 1
            ? '1 difference.'
            : `${differences} differences.`,
      );
      this.selection.emit({
        id: version.id,
        number: version.number,
        when: this.when(version.at),
        same,
      });
      return;
    }
    if (result.problem.code === POST_REVISION_NOT_FOUND_CODE) {
      this.comparing.set({ kind: 'gone' });
      return;
    }
    this.problem(result.problem, () =>
      this.comparing.set({ kind: 'failed', busy: result.problem.status === 429 }),
    );
  }

  /** The answers every call shares: a session that ended, and a post that is no longer here. */
  private problem(problem: ApiProblem, otherwise: () => void): void {
    if (problem.status === 401) {
      this.signedOut.emit(problem);
      return;
    }
    if (
      problem.code === POST_NOT_FOUND_CODE ||
      problem.code === 'site-not-found' ||
      problem.code === 'not-found'
    ) {
      this.listing.set({ kind: 'gone' });
      this.chosen.set(null);
      this.selection.emit(null);
      // What was focused has gone with the comparison.
      this.focusAfterRender(() => this.listHeading()?.nativeElement);
      return;
    }
    otherwise();
  }

  private versionButton(id: string): HTMLElement | null {
    return this.host.querySelector<HTMLElement>(`[data-version="${CSS.escape(id)}"]`);
  }

  private focusAfterRender(target: () => HTMLElement | null | undefined): void {
    afterNextRender(() => target()?.focus(), { injector: this.injector });
  }
}
