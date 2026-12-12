import { Injectable } from '@angular/core';
import { PageDataDocument } from './generated/page-data';
import { pageDataExamples } from './generated/page-data.examples';
import { PageDataSource } from './page-data';

/**
 * The contract's post example at `/` (PP7.2b), until PP7.13 reads page data from PantryPress.Site. Server only: the
 * examples never reach the browser's bundle.
 */
@Injectable()
export class FakePageDataSource extends PageDataSource {
  override load(path: string): Promise<PageDataDocument | null> {
    return Promise.resolve(path === '/' ? pageDataExamples.post : null);
  }
}
