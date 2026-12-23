import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import {
  BodySegment,
  HtmlSegment,
  PageDataDocument,
  RecipeCardSegment,
} from '../page-data/generated/page-data';
import { SiteShell } from '../shell/site-shell';
import { HelloBody } from './hello-body';
import { ServingSwitch } from './serving-switch';

/**
 * The spike's one page (PP7.2), reading the generated contract since PP7.2b: a post's title, its excerpt and date, and
 * its first recipe card's sizes. Its words are server HTML that never hydrates (`hydrate never`: their code is never sent
 * to the browser); the servings switch is the one island, hydrated on the reader's first interaction with it. Since PP7.5
 * it sits in the site's frame, which owns `main`. PP7.6 replaces it with the post page.
 */
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [HelloBody, ServingSwitch, SiteShell],
  selector: 'pps-hello-page',
  templateUrl: './hello-page.html',
})
export class HelloPage {
  readonly document = input.required<PageDataDocument>();

  protected readonly post = computed(() => {
    const page = this.document().page;
    return page.kind === 'post' ? page : null;
  });

  protected readonly paragraphs = computed(() => {
    const post = this.post();
    return post === null
      ? []
      : [post.excerpt, `Published ${post.published.text}.`].filter((p): p is string => p !== null);
  });

  /** The body's sanitized HTML, in order (PP7.3). */
  protected readonly html = computed(
    () =>
      this.post()?.body.filter((segment): segment is HtmlSegment => segment.kind === 'html') ?? [],
  );

  protected readonly card = computed(
    () =>
      this.post()?.body.find((segment): segment is RecipeCardSegment => isCard(segment))?.card ??
      null,
  );

  /** The card's sizes in the unit system it shows first, and which of them that is (1×: RND-003's no-JS default). */
  protected readonly sizes = computed(() => {
    const card = this.card();
    if (card === null) {
      return { variants: [], start: 0 };
    }
    const first = card.variants[card.defaultVariant];
    const variants = card.variants.filter((variant) => variant.units === first?.units);
    return { variants, start: Math.max(0, variants.indexOf(first)) };
  });
}

function isCard(segment: BodySegment): segment is RecipeCardSegment {
  return segment.kind === 'recipe-card';
}
