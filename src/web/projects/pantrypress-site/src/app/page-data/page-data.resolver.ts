import { PLATFORM_ID, TransferState, inject, isDevMode, makeStateKey } from '@angular/core';
import { isPlatformServer } from '@angular/common';
import { ResolveFn } from '@angular/router';
import { PageDataDocument } from './generated/page-data';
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
    transfer.set(PAGE_DATA_KEY, { path, data });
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

function pathOf(url: string): string {
  const end = url.search(/[?#]/);
  return end === -1 ? url : url.slice(0, end);
}
