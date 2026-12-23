import { PLATFORM_ID, TransferState, inject, isDevMode, makeStateKey } from '@angular/core';
import { isPlatformServer } from '@angular/common';
import { ResolveFn } from '@angular/router';
import { PageDataDocument, RecipeCard } from './generated/page-data';
import { PageDataSource } from './page-data';

interface DeliveredPageData {
  readonly path: string;
  readonly data: PageDataDocument;
}

/** Where the server leaves the page data it rendered with, for the browser's hydration (`ng-state`, JSON). */
export const PAGE_DATA_KEY = makeStateKey<DeliveredPageData>('pp-page-data');

/**
 * The one data access on the public site (PP-D08). On the server it loads the page's data once and leaves it in the
 * document; in the browser it reads that back and never fetches, so hydration sees exactly what was rendered.
 */
export const pageDataResolver: ResolveFn<PageDataDocument> = async (_route, state) => {
  const path = pathOf(state.url);
  const transfer = inject(TransferState);

  if (isPlatformServer(inject(PLATFORM_ID))) {
    const data = await inject(PageDataSource).load(path);
    if (data === null) {
      // A failed navigation is answered by server.ts's fall-through, Express's plain 404, until PP7.13a answers
      // not-found itself - and answers a source that fails with a 5xx, never this path. Never an empty render.
      throw new Error(`No page data for ${path}.`);
    }
    transfer.set(PAGE_DATA_KEY, { path, data: forBrowser(data) });
    return data;
  }

  const delivered = transfer.get(PAGE_DATA_KEY, null);
  if (delivered === null || delivered.path !== path) {
    // A failed navigation would let hydration clear the server's page, leaving the reader less than with JavaScript
    // off (PP7.2 review, proven in e2e-site). The navigation is left unfinished instead: nothing claims or removes the
    // server-rendered view, and the page stays exactly as rendered, like the page without JavaScript.
    console.error(
      isDevMode()
        ? `Page data for ${path} was not delivered with the page; the browser never fetches it, so links are plain hrefs.`
        : 'Page data missing.',
    );
    return new Promise<never>(() => undefined);
  }
  return delivered.data;
};

/**
 * What the browser is handed (PP7.6): only what hydrates reads. Everything else renders inside `@defer (hydrate never)`
 * and is never read in the browser again, so sending it would only send it twice:
 *
 * - The head keeps its title, which the frame writes into the document again; its description, address, Open Graph, and
 *   structured data (PP7.10) are the server's alone.
 * - A post keeps its kind and its body's parts, each in its place and kind, so the list the page hydrates is the one the
 *   server rendered; a part's HTML is left out, and so is all of a recipe card but the part that wakes (PP7.7, PP7.8).
 *   `cardForBrowser` keeps only what the controls bind - the sizes and unit systems they switch between, the steps, the
 *   times whose yield changes with the size, and the anchor their labels are named under - and husks the rest, which
 *   renders on the server and never hydrates. The top of the post - breadcrumb, excerpt, byline, dates, image, filing,
 *   jump - is left out.
 *
 * The page data the server renders with is never changed.
 */
export function forBrowser(data: PageDataDocument): PageDataDocument {
  const page = data.page;
  if (page.kind === 'print') {
    // A recipe's print page (PP7.9) wakes nothing at all: its card renders inside `hydrate never`, and the only words
    // its own markup binds are the post's title and address and the card's anchor, which names the section.
    return {
      ...data,
      page: {
        ...page,
        head: { ...page.head, description: null, openGraph: null, jsonLd: null },
        card: cardForBrowser(page.card, false),
      },
    };
  }
  if (page.kind !== 'post') {
    // A site page's body (PP8.4) leaves its HTML out the same way once its page renders it in `hydrate never`.
    return data;
  }
  return {
    ...data,
    page: {
      ...page,
      head: {
        title: page.head.title,
        description: null,
        canonicalUrl: null,
        robots: page.head.robots,
        openGraph: null,
        jsonLd: null,
      },
      breadcrumbs: [],
      excerpt: null,
      byline: null,
      updated: null,
      featuredImage: null,
      categories: [],
      tags: [],
      jumpToRecipe: null,
      body: page.body.map((segment) =>
        segment.kind === 'html'
          ? { kind: 'html', html: '' }
          : { kind: 'recipe-card', card: cardForBrowser(segment.card) },
      ),
    },
  };
}

/**
 * What a recipe card hands the browser (PP7.7, PP7.8): the part its controls wake into, and nothing else. Everything the
 * card shows around them - its title, summary, photo, byline, print address, equipment, notes, nutrition and filing -
 * renders inside `@defer (hydrate never)`, so sending it would only send it twice.
 *
 * What is kept is the card's largest piece, and deliberately: every size in every unit system, with every ingredient
 * line in full, because the controls switch between them and the browser never fetches page data again (PP-D08). How
 * many of those sizes a build makes - the fixed four, and how many numbers of servings beside them - is what decides how
 * much this is (the PP7.2b hand-off, open for PP7.11). A print page has no controls to wake, so it keeps none of it
 * (`controls: false`): the card there renders whole on the server and is never claimed.
 */
export function cardForBrowser(card: RecipeCard, controls = true): RecipeCard {
  return {
    anchor: card.anchor,
    times: controls ? card.times : { prep: null, cook: null, additional: null, total: null },
    offersServings: card.offersServings,
    defaultVariant: controls ? card.defaultVariant : 0,
    variants: controls ? card.variants : [],
    steps: controls ? card.steps : [],
    printHref: '',
    title: '',
    summary: null,
    image: null,
    author: null,
    equipment: [],
    notes: [],
    courses: [],
    cuisines: [],
    diets: [],
    allergens: [],
    nutrition: null,
    video: null,
  };
}

function pathOf(url: string): string {
  const end = url.search(/[?#]/);
  return end === -1 ? url : url.slice(0, end);
}
