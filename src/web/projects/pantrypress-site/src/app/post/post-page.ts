import {
  ChangeDetectionStrategy,
  Component,
  ViewEncapsulation,
  computed,
  input,
} from '@angular/core';
import { BodyHtml } from '../page-data/body-html';
import {
  BodySegment,
  HtmlSegment,
  PageDataDocument,
  RecipeCard,
} from '../page-data/generated/page-data';
import { SiteShell } from '../shell/site-shell';
import { PostHead } from './post-head';
import { RecipeSlot } from './recipe-slot';

/** A body's part as the page lays it out: its sanitized HTML, or a recipe card's slot. */
type BodyPart =
  | { readonly kind: 'html'; readonly segment: HtmlSegment }
  | { readonly kind: 'recipe-card'; readonly card: RecipeCard };

function partOf(segment: BodySegment): BodyPart {
  return segment.kind === 'html'
    ? { kind: 'html', segment }
    : { kind: 'recipe-card', card: segment.card };
}

/**
 * A post (PP7.6, RND-001), in the site's frame: one `<article>` holding the top of the post (`PostHead`: breadcrumb,
 * header, featured image), then its body in order - each part of sanitized HTML through `ppsBodyHtml`, the one place the
 * site inserts HTML (PP7.3), and each recipe card in its slot - then the places later phases fill. Page data for any
 * other kind of page renders the frame alone, until PP7.13a and PP8 route them.
 *
 * What never changes after the server renders it sits in `@defer (hydrate never)`, so its code never reaches the browser
 * and the browser never needs its words (the resolver leaves them out of what it hands over): the top of the post, every
 * part of HTML, and each card's own static parts, which the card itself holds (PP7.7). A card's slot is not deferred
 * here, because a block that never hydrates cannot hold one that does, and the card's controls do (PP7.8). What hydrates
 * is this page's own list of parts, each in its place and kind, so those controls can wake in their card.
 *
 * Empty placeholders until their phases (the restriction): the after-card ad, right after the post's first card and only
 * when it has one (spec 13.1, MON-002; PP15), and ratings and comments after the body (PP12). The rating summary's is in
 * the header. Styled only by `post.css`.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  imports: [BodyHtml, PostHead, RecipeSlot, SiteShell],
  selector: 'pps-post-page',
  template: `
    <pps-site-shell [document]="document()">
      @if (post(); as post) {
        <article class="pps-post">
          @defer (hydrate never) {
            <pps-post-head [post]="post" [locale]="document().site.locale" />
          }
          @for (part of parts(); track $index) {
            @switch (part.kind) {
              @case ('html') {
                @defer (hydrate never) {
                  <div class="pps-prose" [ppsBodyHtml]="part.segment"></div>
                }
              }
              @case ('recipe-card') {
                <pps-recipe-slot [card]="part.card" [locale]="document().site.locale" />
                @if ($index === firstCard()) {
                  <div class="pps-slot" data-slot="ad-after-card"></div>
                }
              }
            }
          }
          <div class="pps-slot" data-slot="reviews"></div>
        </article>
      }
    </pps-site-shell>
  `,
})
export class PostPageView {
  readonly document = input.required<PageDataDocument>();

  protected readonly post = computed(() => {
    const page = this.document().page;
    return page.kind === 'post' ? page : null;
  });

  protected readonly parts = computed(() => this.post()?.body.map(partOf) ?? []);

  /** Where the post's first recipe card is among its parts; the after-card ad's place follows it. */
  protected readonly firstCard = computed(() =>
    this.parts().findIndex((part) => part.kind === 'recipe-card'),
  );
}
