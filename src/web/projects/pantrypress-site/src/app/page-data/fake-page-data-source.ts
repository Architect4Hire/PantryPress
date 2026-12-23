import { Injectable } from '@angular/core';
import { PageDataDocument, PostPage, PrintPage, RecipeCardSegment } from './generated/page-data';
import { pageDataExamples } from './generated/page-data.examples';
import { PageDataSource } from './page-data';

const POST: readonly string[] = ['/', '/lemon-tart'];
const PRINT = '/lemon-tart/print';

/**
 * The print page below `/lemon-tart`, built from that post's own card rather than from the contract's print example
 * (which is another recipe's, and carries no photo): the browser runs can then switch the photo off a real page, which
 * is the one thing on a print page that answers a reader (PP7.9). The print example itself is what the golden files pin.
 */
function printPage(): PageDataDocument {
  const post = pageDataExamples.post as PageDataDocument;
  const page = post.page as PostPage;
  const card = (page.body.find((segment) => segment.kind === 'recipe-card') as RecipeCardSegment)
    .card;
  const print: PrintPage = {
    kind: 'print',
    head: {
      title: `${page.title} (print)`,
      description: null,
      canonicalUrl: page.head.canonicalUrl,
      robots: 'noindex',
      openGraph: null,
      jsonLd: null,
    },
    card,
    postTitle: page.title,
    postUrl: `${post.site.origin}/lemon-tart/`,
  };
  return { ...post, page: print };
}

/**
 * The contract's post example at `/` (PP7.2b), and at `/lemon-tart` too since PP7.5, so the browser runs see a page off
 * the root, with that post's recipe as a print page below it (PP7.9) - until PP7.13 reads page data from
 * PantryPress.Site. Server only: the examples never reach the browser's bundle.
 */
@Injectable()
export class FakePageDataSource extends PageDataSource {
  override load(path: string): Promise<PageDataDocument | null> {
    if (path === PRINT) {
      return Promise.resolve(printPage());
    }
    return Promise.resolve(POST.includes(path) ? pageDataExamples.post : null);
  }
}
