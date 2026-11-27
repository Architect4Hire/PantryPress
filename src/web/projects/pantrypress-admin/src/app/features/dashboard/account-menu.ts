import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { PpButton, PpDropdown, PpDropdownItem, PpIcon, PpToaster } from '@pantrypress/ui';
import { DocumentLoad } from '../../core/navigation/document-load';
import { PostDrafts } from '../../core/posts/post-drafts';
import { RecipeDrafts } from '../../core/recipes/recipe-drafts';
import { SessionClient } from '../../core/session/session-client';
import { PendingInvitation } from '../../core/sites/pending-invitation';

/**
 * The signed-in person's menu (PP3.9): who is signed in, and signing out. Signing out ends the session at the API as
 * well as in this browser (`SessionClient.signOut`), forgets any invitation waiting here, and loads the home page as a
 * new document, so nothing of the session stays in memory. A refusal keeps the session and says why in a toast, since
 * the menu that was pressed has closed.
 *
 * `layout="inline"` draws the same two things without a panel of their own - who is signed in, then a Sign out button -
 * for a place that is already a panel: the narrow screen's menu drawer.
 */
@Component({
  selector: 'ppa-account-menu',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PpButton, PpDropdown, PpDropdownItem, PpIcon],
  template: `
    @if (layout() === 'inline') {
      @if (caption(); as caption) {
        <p class="who">{{ caption }}</p>
      }
      <button pp-button class="out" (click)="signOut()">
        <pp-icon name="sign-out" />
        Sign out
      </button>
    } @else {
      <pp-dropdown label="Account" align="end" side="auto" block [caption]="caption()">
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
    .out {
      inline-size: 100%;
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
  private readonly documents = inject(DocumentLoad);
  private readonly toaster = inject(PpToaster);
  private readonly busy = signal(false);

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
        // Unsaved recipe and post edits are the blogger's own words: they leave this device with the session (PP4.13,
        // PP5.11).
        this.drafts.clearAll();
        this.postDrafts.clearAll();
        this.documents.to('/');
        return;
      }
      this.toaster.show({ tone: 'danger', message: result.problem.title });
    } finally {
      this.busy.set(false);
    }
  }
}
