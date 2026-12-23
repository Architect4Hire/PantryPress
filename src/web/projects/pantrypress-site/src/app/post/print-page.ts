import {
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { PageDataDocument } from '../page-data/generated/page-data';
import { SiteShell } from '../shell/site-shell';
import { fixedWordsLanguage } from '../shell/site-attributes';
import { RecipeSlot } from './recipe-slot';
import { PRINT_FROM, PRINT_NOTE, PRINT_PHOTO } from './recipe-words';

/** The switch that keeps the photo off the paper, named once: one card on a page, so one switch. */
const PHOTO_SWITCH = 'print-photo';

/**
 * A recipe's print page (PP7.9, RND-008): the recipe card and nothing else, with a switch for its photo and, at the
 * foot, the post it came from. The site's frame is not printed - no header, no footer links, no post - because what a
 * reader wants on paper is the recipe (RND-008); the frame's root is still here, because the theme's tokens live on it,
 * and the card sits in the same box it does on a post (`RecipeSlot`), so one place writes the card's border and name.
 *
 * The page says what it is for, because it holds no script and so cannot open the browser's print dialog itself, and a
 * reader who pressed Print on the card must know what to do next. The foot's address is a link back to the post on
 * screen, and the same words on paper.
 *
 * **The photo's switch needs no JavaScript.** It is the browser's own checkbox, and the sheet reads it (`:has()`), so it
 * works with scripting off and costs no script at all - which a page whose whole purpose is paper should not spend
 * (ARCH-008, RND-007). Where a browser cannot read it the photo prints, which is the safe way to be wrong. Nothing on
 * this page hydrates - the whole of it renders inside `@defer (hydrate never)`, so none of its code reaches the browser
 * and the resolver hands over none of its words - and the card is shown at the size page data names, since the controls
 * that change it are a post's (PP7.8) and a page may not render differently for a query string (ARCH-005). The switch
 * keeps working because it is the browser's own element and the sheet's own rule: nothing claims it, so nothing can
 * take it away.
 *
 * What prints and what does not is `print.css`, the one place the site says what happens on paper.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [RecipeSlot, SiteShell],
  selector: 'pps-print-page',
  template: `
    <pps-site-shell [document]="document()" bare>
      @defer (hydrate never) {
        @if (page(); as page) {
          <div class="pps-print">
            <p class="pps-print__note" [attr.lang]="wordsLanguage()">{{ note }}</p>
            @if (page.card.image !== null) {
              <p class="pps-print__switch">
                <input type="checkbox" [attr.id]="photoSwitch" checked />
                <label [attr.for]="photoSwitch" [attr.lang]="wordsLanguage()">{{
                  photoLabel
                }}</label>
              </p>
            }
            <pps-recipe-slot [card]="page.card" [locale]="document().site.locale" forPrint />
            <!-- &ngsp; keeps the one space between a word and what follows it, which a line break would not. -->
            <p class="pps-print__from">
              <span [attr.lang]="wordsLanguage()">{{ from }}</span
              >&ngsp;{{ page.postTitle }} &mdash;&ngsp;
              @if (postLink(); as href) {
                <a [href]="href">{{ postAddress() }}</a>
              } @else {
                {{ postAddress() }}
              }
            </p>
          </div>
        }
      }
    </pps-site-shell>
  `,
})
export class PrintPageView {
  readonly document = input.required<PageDataDocument>();

  protected readonly photoSwitch = PHOTO_SWITCH;
  protected readonly photoLabel = PRINT_PHOTO;
  protected readonly note = PRINT_NOTE;
  protected readonly from = PRINT_FROM;

  /**
   * The post's address as a reader reads it on paper: without its scheme, which is machine noise on a printed sheet and
   * which a browser does not need typed back. The link on screen keeps the whole address.
   */
  protected readonly postAddress = computed(() =>
    (this.page()?.postUrl ?? '').replace(/^https?:\/\//, ''),
  );

  /**
   * The way back to the post on screen, when the address page data gives is the site's own: anything else is a builder's
   * mistake, and the foot says it as words rather than lead a reader off the blog (as the card's print link is checked).
   */
  protected readonly postLink = computed(() => {
    const url = this.page()?.postUrl ?? '';
    const origin = this.document().site.origin;
    return url === origin || url.startsWith(`${origin}/`) ? url : null;
  });

  protected readonly page = computed(() => {
    const page = this.document().page;
    return page.kind === 'print' ? page : null;
  });

  protected readonly wordsLanguage = computed(() =>
    fixedWordsLanguage(this.document().site.locale),
  );
}
