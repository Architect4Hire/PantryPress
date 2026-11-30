import { NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Title } from '@angular/platform-browser';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  PpButton,
  PpEmptyState,
  PpList,
  type PpListStatus,
  PpPageHeader,
  type PpPageTurn,
  PpStatusPill,
  PpTab,
  PpTabs,
} from '@pantrypress/ui';
import { map } from 'rxjs';
import { PostsClient, type PostSummary } from '../../core/posts/posts-client';
import { signInFor } from '../../core/session/session-guards';
import { DashboardSites } from '../dashboard/dashboard-sites';
import { isMissed, statusPill } from './publish/publish-panel-state';

/** Which posts the list shows: every post, or a reviewer's queue of those waiting for review (PP5.17, PP5.18). */
export type PostListTab = 'all' | 'review';

/**
 * The site's posts (PP5.11): the way into the post editor, most recently edited first, a page at a time, with New post
 * as the one primary action. An Author sees only their own posts, because the API answers only those (SITE-010). Search,
 * filters, and the trash are for a later prompt; this list is the editor's front door.
 *
 * An Editor or Owner also has "Waiting for review" (`?review=submitted`, PP5.18): the posts Authors submitted, which they
 * approve or send back from each post's Publish panel. An Author has no queue, so the tab is not offered.
 */
@Component({
  selector: 'ppa-post-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    NgTemplateOutlet,
    PpButton,
    PpEmptyState,
    PpList,
    PpPageHeader,
    PpStatusPill,
    PpTab,
    PpTabs,
    RouterLink,
  ],
  template: `
    <pp-page-header
      heading="Posts"
      description="Every post on this site, most recently edited first."
    >
      <a ppPageActions pp-button variant="primary" [routerLink]="link('new')">New post</a>
    </pp-page-header>
    @if (reviewer()) {
      <pp-tabs label="Which posts" [selected]="tab()" (selectedChange)="chooseTab($event)">
        <pp-tab key="all" label="All posts">
          @if (tab() === 'all') {
            <ng-container *ngTemplateOutlet="list" />
          }
        </pp-tab>
        <pp-tab key="review" label="Waiting for review">
          @if (tab() === 'review') {
            <ng-container *ngTemplateOutlet="list" />
          }
        </pp-tab>
      </pp-tabs>
    } @else {
      <ng-container *ngTemplateOutlet="list" />
    }
    <ng-template #list>
      <pp-list
        [label]="tab() === 'review' ? 'Posts waiting for review' : 'Posts'"
        [status]="status()"
        [empty]="items().length === 0 && status() === 'ready'"
        loadingText="Loading posts"
        errorText="Your posts couldn't be loaded. Check your connection and try again."
        [page]="cursors().length"
        [hasPrevious]="cursors().length > 1"
        [hasNext]="nextCursor() !== null"
        (pageChange)="turn($event)"
        (retry)="reload()"
      >
        <ul class="rows">
          @for (post of items(); track post.id) {
            <li class="post">
              <div class="about">
                <a class="title" [routerLink]="link(post.id)">{{ post.title }}</a>
                <span class="meta">
                  Edited <time [attr.datetime]="post.updatedAt">{{ edited(post.updatedAt) }}</time>
                </span>
              </div>
              <span class="pills">
                @if (pill(post); as pill) {
                  <pp-status-pill [tone]="pill.tone">{{ pill.words }}</pp-status-pill>
                }
                @if (post.review === 'submitted') {
                  <pp-status-pill tone="info">Waiting for review</pp-status-pill>
                } @else if (post.review === 'returned') {
                  <pp-status-pill tone="warning">Sent back</pp-status-pill>
                }
              </span>
            </li>
          }
        </ul>
        @if (tab() === 'review') {
          <pp-empty-state
            ppListEmpty
            heading="Nothing waiting for review"
            description="When a writer submits a post for review, it shows here."
            [level]="2"
          />
        } @else {
          <pp-empty-state
            ppListEmpty
            heading="No posts yet"
            description="Write your first post. It's saved as you type, and nobody sees it yet."
            [level]="2"
          >
            <a pp-button [routerLink]="link('new')">New post</a>
          </pp-empty-state>
        }
      </pp-list>
    </ng-template>
  `,
  styles: `
    /* One panel of rows split by hairlines, as the recipe library draws its own. */
    .rows {
      display: grid;
      margin: 0;
      padding: 0;
      overflow: hidden;
      list-style: none;
      border: 1px solid var(--line-subtle);
      border-radius: var(--r-lg);
      background: var(--surface);
      box-shadow: var(--shadow-1);
    }
    /* The whole row answers a press, through the title link's box stretched over it; still one tab stop. */
    .post {
      position: relative;
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2) var(--space-4);
      align-items: center;
      justify-content: space-between;
      padding: var(--space-4) var(--space-5);
      transition: background-color var(--dur-1) var(--ease-standard);
    }
    .post + .post {
      border-block-start: 1px solid var(--line-subtle);
    }
    @media (hover: hover) {
      .post:hover {
        background: var(--surface-2);
      }
    }
    .post:active {
      background: var(--surface-2);
    }
    .post:has(.title:focus-visible) {
      outline: 2px solid var(--focus);
      outline-offset: -2px;
    }
    .about {
      display: grid;
      gap: var(--space-1);
      min-inline-size: 0;
    }
    .title {
      color: var(--accent-text);
      font-weight: 600;
      overflow-wrap: anywhere;
    }
    .title::after {
      position: absolute;
      inset: 0;
      content: '';
    }
    .title:focus-visible {
      outline: none;
    }
    .meta {
      color: var(--muted);
      font-size: var(--text-1);
    }
    .pills {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
    }
  `,
})
export class PostList {
  private readonly posts = inject(PostsClient);
  private readonly sites = inject(DashboardSites);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  /** When the list was read: a post set for a time well before it was missed. */
  private readonly readAt = signal(0);
  protected readonly status = signal<PpListStatus>('loading');
  protected readonly items = signal<readonly PostSummary[]>([]);
  protected readonly nextCursor = signal<string | null>(null);
  /** The cursor each page was asked with; the first page has none. */
  protected readonly cursors = signal<readonly (string | null)[]>([null]);
  private asking = 0;

  private readonly site = computed(() => {
    const current = this.sites.current();
    return current.kind === 'ready' ? current.site : null;
  });
  /** Only an Editor or Owner reviews posts, so only they have a queue. */
  protected readonly reviewer = computed(() => {
    const role = this.site()?.role;
    return role === 'owner' || role === 'editor';
  });
  private readonly asked = toSignal(
    this.route.queryParamMap.pipe(
      map((params): PostListTab => (params.get('review') === 'submitted' ? 'review' : 'all')),
    ),
    { initialValue: 'all' as PostListTab },
  );
  protected readonly tab = computed<PostListTab>(() => (this.reviewer() ? this.asked() : 'all'));

  constructor() {
    const title = inject(Title);
    effect(() => {
      const site = this.site();
      title.setTitle(site ? `Posts - ${site.name} - PantryPress` : 'Posts - PantryPress');
      this.tab();
      if (site !== null) {
        // Another list: nothing of the one before is shown as this one's, and none of its cursors is sent with it.
        untracked(() => {
          this.cursors.set([null]);
          this.nextCursor.set(null);
          this.items.set([]);
          void this.load([null]);
        });
      }
    });
  }

  protected link(id: string): string[] {
    return ['/dashboard/sites', this.site()?.slug ?? '', 'posts', id];
  }

  protected pill(post: PostSummary) {
    return statusPill(post.status, isMissed(post, this.readAt()));
  }

  protected chooseTab(key: string | undefined): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { review: key === 'review' ? 'submitted' : null },
      queryParamsHandling: 'merge',
    });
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

  private async load(cursors: readonly (string | null)[]): Promise<void> {
    const site = this.site();
    if (site === null) {
      return;
    }
    // The newest ask wins: a tab chosen while a page is on its way never shows the other tab's posts.
    const asked = ++this.asking;
    this.status.set('loading');
    const cursor = cursors[cursors.length - 1];
    const result = await this.posts.list(site.slug, {
      ...(cursor === null ? {} : { cursor }),
      ...(this.tab() === 'review' ? { review: 'submitted' as const } : {}),
    });
    if (asked !== this.asking) {
      return;
    }
    if (!result.ok) {
      if (result.problem.status === 401) {
        await this.router.navigateByUrl(signInFor(this.router, this.router.url, result.problem));
        return;
      }
      this.status.set('error');
      return;
    }
    this.cursors.set(cursors);
    this.readAt.set(Date.now());
    this.items.set(result.value.items);
    this.nextCursor.set(result.value.nextCursor);
    this.status.set('ready');
  }
}
