import { Injectable } from '@angular/core';
import { PageDataDocument } from './generated/page-data';
import { pageDataExamples } from './generated/page-data.examples';
import { PageDataSource } from './page-data';

const PATHS: readonly string[] = ['/', '/lemon-tart'];

/**
 * The contract's post example at `/` (PP7.2b), and at `/lemon-tart` too since PP7.5, so the browser runs see a page off
 * the root - until PP7.13 reads page data from PantryPress.Site. Server only: the examples never reach the browser's
 * bundle.
 */
@Injectable()
export class FakePageDataSource extends PageDataSource {
  override load(path: string): Promise<PageDataDocument | null> {
    return Promise.resolve(PATHS.includes(path) ? pageDataExamples.post : null);
  }
}
