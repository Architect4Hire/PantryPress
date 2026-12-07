import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { PpButton, PpDropdown, PpDropdownItem, PpIcon, PpToaster } from '@pantrypress/ui';
import { ACCOUNT_PATH } from '../../core/navigation/account-path';
import { PhotoDrafts } from '../../core/media/photo-drafts';
import { DocumentLoad } from '../../core/navigation/document-load';
import { PostDrafts } from '../../core/posts/post-drafts';
import { RecipeDrafts } from '../../core/recipes/recipe-drafts';
import { SessionClient } from '../../core/session/session-client';
import { PendingInvitation } from '../../core/sites/pending-invitation';

/**
 * The signed-in person's menu (PP3.9): who is signed in, the account's own screens, and signing out. Signing out ends the session at the API as
 * well as in this browser (`SessionClient.signOut`), forgets any invitation waiting here, and loads the home page as a
 * new document, so nothing of the session stays in memory. A refusal keeps the session and says why in a toast, since
 * the menu that was pressed has closed.
 *
 * `layout="inline"` draws the same things without a panel of their own - who is signed in, the account's screens, then a
 * Sign out button - for a place that is already a panel: the narrow screen's menu drawer. There a link is an ordinary
 * link in the drawer, and the shell closes the drawer when one is pressed.
 *
 * Your name (PP5.19b) is the account's, not a site's, so it is reached from here rather than from a site's navigation.
 */
@Component({
  selector: 'ppa-account-menu',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PpButton, PpDropdown, PpDropdownItem, PpIcon, RouterLink, RouterLinkActive],
  template: `
    @if (layout() === 'inline') {
      @if (caption(); as caption) {
        <p class="who">{{ caption }}</p>
      }
      <a
        pp-button
        class="screen"
        variant="secondary"
        [routerLink]="accountPath"
        routerLinkActive
        ariaCurrentWhenActive="page"
        [routerLinkActiveOptions]="{ exact: true }"
      >
        <pp-icon name="account" />
        Your name
      </a>
      <button pp-button class="out" (click)="signOut()">
        <pp-icon name="sign-out" />
        Sign out
      </button>
    } @else {
      <pp-dropdown label="Account" align="end" side="auto" block [caption]="caption()">
        <a
          pp-dropdown-item
          [routerLink]="accountPath"
          routerLinkActive
          ariaCurrentWhenActive="page"
          [routerLinkActiveOptions]="{ exact: true }"
          >Your name</a
        >
        <button pp-dropdown-item (click)="signOut()">Sign out</button>
      </pp-dropdown>
    }
  `,
  styles: `
    .who {
      margin: 0 0 var(--space-3);
      color: var(--muted);
      font-size: var(--text-1);
      overflow-wrap: anywhere;
    }
    .screen,
    .out {
      inline-size: 100%;
    }
    .screen {
      margin-block-end: var(--space-3);
    }
    /* The screen the reader is on, drawn as the panel's own items draw it: a bar at the start, the tint, and weight,
       never color alone. */
    .screen[aria-current]:not([aria-current='false']) {
      box-shadow: inset 0.1875rem 0 0 0 var(--accent);
      background: var(--accent-soft);
      font-weight: 600;
    }
  `,
})
export class AccountMenu {
  /** A menu of its own (`menu`), or its words and button laid out in a panel that holds it (`inline`). */
  readonly layout = input<'menu' | 'inline'>('menu');

  private readonly sessions = inject(SessionClient);
  private readonly invitation = inject(PendingInvitation);
  private readonly drafts = inject(RecipeDrafts);
  private readonly postDrafts = inject(PostDrafts);
  private readonly photoDrafts = inject(PhotoDrafts);
  private readonly documents = inject(DocumentLoad);
  private readonly toaster = inject(PpToaster);
  private readonly busy = signal(false);
  /** The account's own screens (PP5.19b), from the one constant the editor's byline picker links to as well. */
  protected readonly accountPath = ACCOUNT_PATH;

  protected readonly caption = computed(() => {
    const email = this.sessions.session()?.email;
    return email ? `Signed in as ${email}` : undefined;
  });

  protected async signOut(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    // The menu closed when it was pressed, so the wait is said aloud.
    this.toaster.announce('Signing you out…');
    try {
      const result = await this.sessions.signOut();
      if (result.ok) {
        this.invitation.clear();
        // Unsaved recipe, post, and photo edits are the blogger's own words: they leave this device with the session
        // (PP4.13, PP5.11, PP6.9).
        this.drafts.clearAll();
        this.postDrafts.clearAll();
        this.photoDrafts.clearAll();
        this.documents.to('/');
        return;
      }
      this.toaster.show({ tone: 'danger', message: result.problem.title });
    } finally {
      this.busy.set(false);
    }
  }
}
