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
 *   server rendered; a part's HTML is left out, and so is every recipe card (PP7.7), which renders whole on the server:
 *   the husk below keeps a card's place in the list and nothing a reader would read twice. PP7.8 puts back the one part
 *   its controls bind - the variants and the steps - and nothing else. The top of the post - breadcrumb, excerpt,
 *   byline, dates, image, filing, jump - is left out.
 *
 * The page data the server renders with is never changed.
 */
export function forBrowser(data: PageDataDocument): PageDataDocument {
  const page = data.page;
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
        segment.kind === 'html' ? { kind: 'html', html: '' } : { kind: 'recipe-card', card: HUSK },
      ),
    },
  };
}

/**
 * A recipe card with nothing in it, which keeps a card's place in the body the browser hydrates (PP7.7). The card
 * renders inside `@defer (hydrate never)`, so no part of it is read in the browser; sending it would only send a post's
 * largest piece twice - every size in every unit system, with every line in full.
 */
const HUSK: RecipeCard = {
  anchor: '',
  printHref: '',
  title: '',
  summary: null,
  image: null,
  author: null,
  times: { prep: null, cook: null, additional: null, total: null },
  offersServings: false,
  defaultVariant: 0,
  variants: [],
  steps: [],
  equipment: [],
  notes: [],
  courses: [],
  cuisines: [],
  diets: [],
  allergens: [],
  nutrition: null,
  video: null,
};

function pathOf(url: string): string {
  const end = url.search(/[?#]/);
  return end === -1 ? url : url.slice(0, end);
}
