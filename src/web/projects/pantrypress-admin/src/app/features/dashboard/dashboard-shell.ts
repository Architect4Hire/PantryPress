import { NgTemplateOutlet } from '@angular/common';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  Injector,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { PpDrawer, PpIcon, PpIconButton } from '@pantrypress/ui';
import { mediaQuery } from '../../core/layout/media-query';
import { isSameScreen } from '../../core/navigation/same-screen';
import { AccountMenu } from './account-menu';
import { DashboardSites } from './dashboard-sites';
import { SITE_SECTIONS } from './site-sections';
import { SiteSwitcher } from './site-switcher';

/**
 * The dashboard's frame (PP3.9, PP-D19): a skip link, then a side bar - the logo linking to your sites, the site
 * switcher, the navigation in labelled groups, and the account menu at its foot - and the one `<main>` the screens draw
 * into. Each screen brings the page's one `h1`. The site comes from the route alone (`DashboardSites`).
 *
 * On a narrow screen the side bar becomes a bar across the top - a Menu button, the logo, and the site switcher, which
 * keeps saying which site this is - and the navigation and the account go into a menu: a drawer from the side the
 * button is on, modal, closed by Escape, its Close button, or a press beside it, with focus back on the button. A link
 * pressed in it closes it at once, before the move, so focus then goes on to the new screen's heading as it does from
 * the side bar. Which of the two is drawn follows the width (`mediaQuery`), so each is in the document only when it is
 * seen and the tab order is always the order on the screen.
 *
 * - After each move inside the dashboard, focus goes to the new screen's heading, so a screen reader hears where it
 *   is; the first screen a document opens on keeps the browser's own start. A site's screen has no heading until the
 *   API has answered for the site, so focus waits on the main area and goes on to the heading once it is drawn.
 * - On a wide screen the side bar stays in view as the page scrolls, but beside the main area, never over it, so it can
 *   cover no focused control (2.4.11) and no scroll padding is owed. On a narrow one the shell fixes nothing in place;
 *   the only part of a screen that sticks is the post editor's formatting row, at a phone's width, within its own box.
 * - It draws no toast region: the app's one is in `app.html` (PP3.8).
 */
@Component({
  selector: 'ppa-dashboard-shell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    AccountMenu,
    NgTemplateOutlet,
    PpDrawer,
    PpIcon,
    PpIconButton,
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    SiteSwitcher,
  ],
  providers: [DashboardSites],
  templateUrl: './dashboard-shell.html',
  styleUrl: './dashboard-shell.css',
})
export class DashboardShell {
  protected readonly sites = inject(DashboardSites);
  protected readonly sections = SITE_SECTIONS;
  protected readonly site = computed(() => {
    const current = this.sites.current();
    return current.kind === 'ready' ? current.site : null;
  });

  /** Whether the side bar is drawn, or the narrow bar and its menu; a test's document draws the side bar. */
  protected readonly wide = mediaQuery('(min-width: 64rem)', true);
  /** Whether the narrow screen's menu is open. */
  protected readonly menuOpen = signal(false);

  private readonly main = viewChild.required<ElementRef<HTMLElement>>('main');
  private readonly injector = inject(Injector);

  constructor() {
    void this.sites.refreshMine();
    const router = inject(Router);
    let path: string | null = null;
    const subscription = router.events.subscribe((event) => {
      if (!(event instanceof NavigationEnd)) {
        return;
      }
      // A move that changes only the query - a search, a filter, a tab (PP4.12b) - stays on the same screen, so focus
      // stays on the control the reader used; moving it would break the tabs pattern and make a select navigate (3.2.2).
      const bare = event.urlAfterRedirects.split(/[?#]/)[0];
      // A move that only gives the screen its address - a new recipe getting its id (PP4.13) - stays put too.
      const navigation = router.currentNavigation() ?? router.lastSuccessfulNavigation();
      const samePath = path === bare || isSameScreen(navigation?.extras.state);
      path = bare;
      // Navigation 1 is the document's own first; every later one is a move the reader made.
      if (event.id > 1 && !samePath) {
        afterNextRender(() => this.focusScreen(), { injector: this.injector });
      }
    });
    inject(DestroyRef).onDestroy(() => subscription.unsubscribe());
    // A window widened past the menu's width puts the side bar back, with the menu closed. The menu's button goes with
    // it, so focus that was in the open menu goes to the screen's heading rather than being lost to the page.
    effect(() => {
      if (this.wide() && untracked(this.menuOpen)) {
        this.menuOpen.set(false);
        afterNextRender(() => this.focusScreen(), { injector: this.injector });
      }
    });
    effect(() => {
      if (this.sites.current().kind !== 'loading' && this.sites.focusParked) {
        afterNextRender(
          () => {
            if (
              this.sites.focusParked &&
              this.main().nativeElement.ownerDocument.activeElement === this.main().nativeElement
            ) {
              this.focusScreen();
            }
          },
          { injector: this.injector },
        );
      }
    });
  }

  /** The skip link moves focus without touching the address, which would be another navigation. */
  protected skip(event: Event): void {
    event.preventDefault();
    this.focusScreen();
  }

  /**
   * A link pressed in the menu closes it now, before the move ends: the menu gives focus back to its button as it
   * closes, and the move then takes it on to the new screen's heading. A press on the link to this screen closes it too.
   * It is on the navigation and on the account block alike, since both hold links (PP5.19b).
   */
  protected chosen(event: Event): void {
    if (event.target instanceof Element && event.target.closest('a[href]')) {
      this.menuOpen.set(false);
    }
  }

  /**
   * While a modal is still closing - the menu, after one of its links was pressed - the screen behind it is inert and
   * cannot take focus, and the modal gives focus back to its opener as it closes. So focus waits for the close, and is
   * moved after that, by a listener that runs after the modal's own.
   */
  private focusScreen(): void {
    const main = this.main().nativeElement;
    const modal = main.ownerDocument.querySelector('dialog[open]');
    if (modal) {
      modal.addEventListener('close', () => this.focusScreen(), { once: true });
      return;
    }
    const heading = main.querySelector<HTMLElement>('h1');
    this.sites.focusParked = heading === null;
    if (heading) {
      heading.tabIndex = -1;
      heading.focus();
    } else {
      main.focus();
    }
  }
}
