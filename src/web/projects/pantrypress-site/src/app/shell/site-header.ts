import {
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { SiteData } from '../page-data/generated/page-data';
import { menuLinks } from './menu-links';

/**
 * The site's header, split style (customization spec 10, the Market preset; PP7.5): the site's name, linking home, with
 * its tagline, and the header menu on the right, which wraps under the name in a narrow container. A menu item whose
 * address a menu may not lead to is dropped (`menuLinks`), and with no item left there is no `nav`. Rendered on the
 * server inside `@defer (hydrate never)`, so its code never reaches the browser. Styled only by `shell.css`. The mark
 * and logo are PP11.6's, the other header styles PP11.8's.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  selector: 'pps-site-header',
  template: `
    <header class="pps-header">
      <div class="pps-wrap pps-header__bar">
        <div class="pps-brand">
          <a class="pps-brand__name" href="/">{{ site().name }}</a>
          @if (site().tagline; as tagline) {
            <p class="pps-brand__tagline">{{ tagline }}</p>
          }
        </div>
        @if (links().length > 0) {
          <nav class="pps-nav" aria-label="Site">
            <ul class="pps-nav__list">
              @for (link of links(); track $index) {
                <li>
                  <a class="pps-nav__link" [href]="link.href">{{ link.label }}</a>
                </li>
              }
            </ul>
          </nav>
        }
      </div>
    </header>
  `,
})
export class SiteHeader {
  readonly site = input.required<SiteData>();

  protected readonly links = computed(() => menuLinks(this.site().navigation.header));
}
