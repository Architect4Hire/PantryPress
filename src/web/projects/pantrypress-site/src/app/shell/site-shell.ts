import {
  booleanAttribute,
  ChangeDetectionStrategy,
  Component,
  Directive,
  DOCUMENT,
  OnInit,
  ViewEncapsulation,
  computed,
  inject,
  input,
} from '@angular/core';
import { PageDataDocument } from '../page-data/generated/page-data';
import {
  colorScheme,
  documentLanguage,
  fixedWordsLanguage,
  siteAttributes,
} from './site-attributes';
import { SiteFooter } from './site-footer';
import { SiteHeader } from './site-header';

/**
 * A page's sidebar (customization spec 11): an `<aside>` the page puts in the shell, which places it beside `main` - never
 * inside it, so it is a landmark of its own - 280px wide, and below the page in a container under 860px. Its widgets
 * (about, search, most popular, the ad slot) come with their own prompts (PP7.6, PP8.11, PP15).
 */
@Directive({
  selector: 'aside[ppsSidebar]',
  host: { class: 'pps-sidebar', '[attr.aria-label]': 'label()' },
})
export class SiteSidebar {
  readonly label = input('Sidebar');
}

/**
 * Every page's frame (PP7.5, THM-007, the Market preset), and the root alone when a page asks for it (`bare`, PP7.9):
 * the site root, `.site`, with the theme's option attributes and
 * the container every layout breakpoint queries; a skip link to `main`; the header; `main`, holding the page, with the
 * page's sidebar beside it; and the footer. The header and footer are server HTML that never hydrates (`hydrate never`:
 * their code is never sent); what hydrates is this frame's own static markup. The page's title, the document's language,
 * and its color scheme come from page data. Styled only by `shell.css`. The only id it writes is `main`, one of
 * `BodyAnchors.ShellIds`, so no heading in a post can take it (PP7.3).
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [SiteFooter, SiteHeader],
  selector: 'pps-site-shell',
  template: `
    <div
      class="site"
      [attr.data-mode]="attributes()['data-mode']"
      [attr.data-header]="attributes()['data-header']"
      [attr.data-layout]="attributes()['data-layout']"
      [attr.data-hero]="attributes()['data-hero']"
      [attr.data-card]="attributes()['data-card']"
      [attr.data-steps]="attributes()['data-steps']"
      [attr.data-btn]="attributes()['data-btn']"
      [attr.data-texture]="attributes()['data-texture']"
      [attr.data-mark]="attributes()['data-mark']"
    >
      <!--
        One slot for the page, whether the frame is whole or bare: a second one in another branch would be a second
        slot, and a page would be projected into neither of them.
      -->
      <div class="pps-frame" [class.pps-frame--bare]="bare()">
        @if (!bare()) {
          <a class="pps-skip" href="#main" [attr.lang]="wordsLanguage()">Skip to content</a>
          @defer (hydrate never) {
            <pps-site-header [site]="document().site" />
          }
        }
        <div [class.pps-wrap]="!bare()" [class.pps-body]="!bare()">
          <main class="pps-main" id="main"><ng-content /></main>
          <ng-content select="aside[ppsSidebar]" />
        </div>
        @if (!bare()) {
          @defer (hydrate never) {
            <pps-site-footer [site]="document().site" />
          }
        }
      </div>
    </div>
  `,
})
export class SiteShell implements OnInit {
  readonly document = input.required<PageDataDocument>();
  /**
   * Whether the page is the frame's root and nothing else: `main` alone, with no header, no footer and no skip link,
   * because there is nothing to skip past. The print page is the one that asks for it (PP7.9, RND-008); the root, the
   * theme's attributes and the document's own title, language and color scheme are still this one component's, so no
   * second page ever writes them and drifts.
   */
  readonly bare = input(false, { transform: booleanAttribute });

  private readonly page = inject(DOCUMENT);

  protected readonly wordsLanguage = computed(() =>
    fixedWordsLanguage(this.document().site.locale),
  );
  protected readonly attributes = computed(() =>
    siteAttributes(this.document().site.theme.attributes),
  );

  ngOnInit(): void {
    const { site, page } = this.document();
    this.page.title = page.head.title;
    const language = documentLanguage(site.locale);
    if (language !== null) {
      this.page.documentElement.lang = language;
    }
    this.setColorScheme(colorScheme(this.attributes()['data-mode']));
  }

  // Written through the document itself, as the title is: Angular's Meta makes its element with the platform's default
  // document, which a test's jsdom is not, and importing platform-browser here would split it out of the main bundle
  // into a shared chunk of its own, which compresses worse (RND-007).
  private setColorScheme(scheme: string): void {
    const head = this.page.head;
    // The server's DOM answers a missing element with undefined, a browser's with null.
    let meta = head.querySelector('meta[name="color-scheme"]') ?? undefined;
    if (meta === undefined) {
      meta = this.page.createElement('meta');
      meta.setAttribute('name', 'color-scheme');
      head.appendChild(meta);
    }
    meta.setAttribute('content', scheme);
  }
}
