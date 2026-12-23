import {
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { SiteData } from '../page-data/generated/page-data';
import { menuLinks } from './menu-links';
import { fixedWordsLanguage } from './site-attributes';

/** Where the "Made with PantryPress" badge leads: the platform's own home (PP-D19). */
export const PLATFORM_HOME = 'https://pantrypress.app/';

/**
 * The site's footer (PP7.5): the site's name, so the footer is never an empty landmark, the footer menu, and the "Made
 * with PantryPress" badge while page data says the site shows it (removing it is an entitlement, BILL-003). The menu
 * drops an item whose address a menu may not lead to (`menuLinks`). The badge's words are English, and say so on a site
 * in another language. Rendered on the server inside `@defer (hydrate never)`, so its code never reaches the browser.
 * Styled only by `shell.css`.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  selector: 'pps-site-footer',
  template: `
    <footer class="pps-footer">
      <div class="pps-wrap pps-footer__bar">
        <p class="pps-footer__name">{{ site().name }}</p>
        @if (links().length > 0) {
          <nav class="pps-footer__nav" aria-label="Footer">
            <ul class="pps-footer__list">
              @for (link of links(); track $index) {
                <li>
                  <a class="pps-footer__link" [href]="link.href">{{ link.label }}</a>
                </li>
              }
            </ul>
          </nav>
        }
        @if (site().madeWithPantryPress) {
          <p class="pps-badge" [attr.lang]="wordsLanguage()">
            <a class="pps-badge__link" [href]="platformHome">Made with PantryPress</a>
          </p>
        }
      </div>
    </footer>
  `,
})
export class SiteFooter {
  readonly site = input.required<SiteData>();
  protected readonly platformHome = PLATFORM_HOME;
  protected readonly links = computed(() => menuLinks(this.site().navigation.footer));
  protected readonly wordsLanguage = computed(() => fixedWordsLanguage(this.site().locale));
}
