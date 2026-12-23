import {
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { PprButton, PprImage } from '@pantrypress/ui/themes';
import { PostPage } from '../page-data/generated/page-data';
import { menuLinks } from '../shell/menu-links';
import { fixedWordsLanguage } from '../shell/site-attributes';
import { isCardAnchor } from './recipe-anchors';

/**
 * How wide the featured image is shown, for the browser to choose a file before the layout is known: the text column at
 * its default width (`--measure`, 720px = 45rem), as the block renderer's `PhotoSizes` says for the body's photos. PP11.9
 * makes both follow the width setting.
 */
export const FEATURED_IMAGE_SIZES = '(min-width: 48rem) 45rem, 100vw';

/**
 * The top of a post (PP7.6, RND-001, SEO-004): the breadcrumb, the post's header - title, excerpt, byline and dates, and
 * "Jump to recipe" when the post has a card to jump to - and the featured image in the text column (the standard hero,
 * spec 11). Rendered on the server inside `@defer (hydrate never)`: nothing in it listens, so its code never reaches the
 * browser. Styled only by `post.css`.
 *
 * - The breadcrumb is page data's links, each allowed as a menu's are (`menuLinks`), then the post itself as the page the
 *   reader is on. Its `BreadcrumbList` is PP7.10's.
 * - The featured image is the page's largest paint, so it is asked for first and never lazily (RND-006); its words are
 *   the post's (`alt=""` is decoration). A post with none shows none.
 * - The words "By", "Published", "Updated", and "Jump to recipe" are the frame's own English until page data carries
 *   them, and say so on a site in another language. The dates are page data's, already in the site's language.
 * - The rating summary is an empty placeholder until PP12 (the restriction).
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [PprButton, PprImage],
  selector: 'pps-post-head',
  template: `
    <nav class="pps-crumbs" aria-label="Breadcrumb">
      <ol class="pps-crumbs__list">
        @for (crumb of crumbs(); track $index) {
          <li class="pps-crumbs__item">
            <a class="pps-crumbs__link" [href]="crumb.href">{{ crumb.label }}</a>
          </li>
        }
        <li class="pps-crumbs__item">
          <span aria-current="page">{{ post().title }}</span>
        </li>
      </ol>
    </nav>
    <header class="pps-post__head">
      <h1 class="pps-post__title">{{ post().title }}</h1>
      @if (post().excerpt; as excerpt) {
        <p class="pps-post__dek">{{ excerpt }}</p>
      }
      <!--
        &ngsp; keeps the one space between a word and what follows, and between the byline's parts, which a line break
        would not: copied, read aloud, or shown without the sheet, they read apart.
      -->
      <p class="pps-post__byline">
        @if (post().byline; as byline) {
          <span><span [attr.lang]="wordsLanguage()">By</span>&ngsp;{{ byline }}</span
          >&ngsp;
        }
        <span
          ><span [attr.lang]="wordsLanguage()">Published</span>&ngsp;<time
            [attr.datetime]="post().published.iso"
            >{{ post().published.text }}</time
          ></span
        >
        @if (post().updated; as updated) {
          &ngsp;<span
            ><span [attr.lang]="wordsLanguage()">Updated</span>&ngsp;<time
              [attr.datetime]="updated.iso"
              >{{ updated.text }}</time
            ></span
          >
        }
      </p>
      @if (jumpTo(); as anchor) {
        <div class="pps-slot" data-slot="rating-summary"></div>
        <p class="pps-post__actions">
          <a pprButton [variant]="'primary'" [href]="'#' + anchor" [attr.lang]="wordsLanguage()"
            >Jump to recipe</a
          >
        </p>
      }
    </header>
    @if (post().featuredImage; as image) {
      <ppr-image class="pps-post__hero" [image]="image" [sizes]="featuredSizes" priority />
    }
  `,
})
export class PostHead {
  readonly post = input.required<PostPage>();
  readonly locale = input.required<string>();

  protected readonly featuredSizes = FEATURED_IMAGE_SIZES;
  protected readonly crumbs = computed(() => menuLinks(this.post().breadcrumbs));
  protected readonly wordsLanguage = computed(() => fixedWordsLanguage(this.locale()));

  /**
   * The card "Jump to recipe" leads to: page data's, only when it is a card's anchor (`isCardAnchor`) and the body holds a
   * card with it.
   */
  protected readonly jumpTo = computed(() => {
    const { jumpToRecipe, body } = this.post();
    return jumpToRecipe !== null &&
      isCardAnchor(jumpToRecipe) &&
      body.some((segment) => segment.kind === 'recipe-card' && segment.card.anchor === jumpToRecipe)
      ? jumpToRecipe
      : null;
  });
}
