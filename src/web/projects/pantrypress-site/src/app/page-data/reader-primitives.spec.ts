import { PprImageData, PprPaginationData } from '@pantrypress/ui/themes';
import { Image, PageDataDocument, Pagination } from './generated/page-data';
import { pageDataExamples } from './generated/page-data.examples';

// PP7.4a: the reader primitives take page data as it comes, with no mapping. They name their own input types, since the
// library never imports the site; these functions only compile while page data's types fit those inputs, so a contract
// change that breaks a primitive fails here.
const asImage = (image: Image): PprImageData => image;
const asPagination = (pagination: Pagination): PprPaginationData => pagination;

/** Every value in a document, at any depth. */
function* walk(value: unknown): Generator<unknown> {
  yield value;
  if (Array.isArray(value)) {
    for (const item of value) yield* walk(item);
  } else if (value !== null && typeof value === 'object') {
    for (const item of Object.values(value)) yield* walk(item);
  }
}

describe('page data as the reader primitives take it', () => {
  const documents: readonly PageDataDocument[] = Object.values(pageDataExamples);
  const all = documents.flatMap((document) => [...walk(document)]);

  it('gives every photo a format the image primitive sends', () => {
    const images = all.filter(
      (value): value is Image =>
        value !== null && typeof value === 'object' && 'sources' in value && 'alt' in value,
    );
    expect(images.length).toBeGreaterThan(0);
    for (const image of images.map(asImage)) {
      for (const source of image.sources) {
        expect(['avif', 'webp', 'jpeg']).toContain(source.format);
      }
    }
  });

  it('gives every list a page within its count', () => {
    const lists = all.filter(
      (value): value is Pagination =>
        value !== null && typeof value === 'object' && 'pageCount' in value,
    );
    expect(lists.length).toBeGreaterThan(0);
    for (const pagination of lists.map(asPagination)) {
      expect(pagination.page).toBeGreaterThanOrEqual(1);
      expect(pagination.page).toBeLessThanOrEqual(pagination.pageCount);
    }
  });
});
