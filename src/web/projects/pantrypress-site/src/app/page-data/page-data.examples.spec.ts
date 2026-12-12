import { PAGE_DATA_SCHEMA_VERSION, PageData, PageDataDocument } from './generated/page-data';
import { pageDataExamples } from './generated/page-data.examples';

// PP7.2b: the examples file holds each example exactly as .NET writes it, `satisfies` the generated types, so compiling
// this spec is the check that the TypeScript accepts what PantryPress.Site will serve. These assertions keep the set whole.
const KINDS: readonly PageData['kind'][] = [
  'post',
  'print',
  'home',
  'category',
  'tag',
  'archive',
  'page',
  'search',
  'error',
];

describe('page-data examples', () => {
  const documents: readonly PageDataDocument[] = Object.values(pageDataExamples);

  it('holds a document of every route kind', () => {
    expect([...new Set(documents.map((document) => document.page.kind))]).toEqual(KINDS);
  });

  it('is written to the schema the types describe', () => {
    expect(new Set(documents.map((document) => document.schemaVersion))).toEqual(
      new Set([PAGE_DATA_SCHEMA_VERSION]),
    );
  });
});
