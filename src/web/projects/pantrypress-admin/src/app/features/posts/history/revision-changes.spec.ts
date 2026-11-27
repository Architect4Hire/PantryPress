import type { TopLevelBlock } from '../../../core/posts/block-document';
import type {
  PostBlockChange,
  PostBlockChangeKind,
  PostRevisionComparison,
} from '../../../core/posts/posts-client';
import {
  blockKind,
  changedFields,
  changeRows,
  formattingOnly,
  kindChange,
  nothingToRestore,
  previewOf,
  unchangedSummary,
  whenKept,
} from './revision-changes';

const p = (text: string): TopLevelBlock =>
  ({ type: 'paragraph', content: [{ type: 'text', text }] }) as TopLevelBlock;

const change = (kind: PostBlockChangeKind, text: string): PostBlockChange => ({
  kind,
  block: p(text),
  fromIndex: kind === 'added' ? null : 0,
  toIndex: kind === 'removed' ? null : 0,
});

function comparison(changes: Partial<PostRevisionComparison> = {}): PostRevisionComparison {
  return {
    from: { revision: 'r1', number: 1, at: '2026-11-27T09:00:00Z' },
    to: { revision: null, number: null, at: '2026-11-27T10:00:00Z' },
    fields: [
      { field: 'title', from: 'Pie', to: 'Pie', changed: false },
      { field: 'slug', from: 'pie', to: 'pie', changed: false },
    ],
    blocks: [change('unchanged', 'Same')],
    ...changes,
  };
}

describe('the body as rows (PP5.12)', () => {
  it('pairs a removed block with the added one that follows it into one change', () => {
    const rows = changeRows([change('removed', 'Old'), change('added', 'New')]);

    expect(rows).toEqual([{ kind: 'changed', before: p('Old'), after: p('New') }]);
  });

  it('pairs runs in order and leaves the rest as they came', () => {
    const rows = changeRows([
      change('removed', 'A'),
      change('removed', 'B'),
      change('added', 'C'),
      change('unchanged', 'D'),
      change('added', 'E'),
      change('removed', 'F'),
    ]);

    expect(rows.map((row) => row.kind)).toEqual([
      'changed',
      'removed',
      'unchanged',
      'added',
      'removed',
    ]);
    expect(rows[0]).toEqual({ kind: 'changed', before: p('A'), after: p('C') });
    expect(rows[1]).toEqual({ kind: 'removed', block: p('B') });
  });

  it('folds each run of unchanged blocks into one row', () => {
    const rows = changeRows([
      change('unchanged', 'A'),
      change('unchanged', 'B'),
      change('added', 'C'),
      change('unchanged', 'D'),
    ]);

    expect(rows).toEqual([
      { kind: 'unchanged', blocks: [p('A'), p('B')] },
      { kind: 'added', block: p('C') },
      { kind: 'unchanged', blocks: [p('D')] },
    ]);
    expect(changeRows([])).toEqual([]);
  });

  it('counts unchanged blocks in words', () => {
    expect(unchangedSummary(1)).toBe('1 part unchanged');
    expect(unchangedSummary(4)).toBe('4 parts unchanged');
  });

  it('lists only the fields that differ', () => {
    const compared = comparison({
      fields: [
        { field: 'title', from: 'Pie', to: 'Tart', changed: true },
        { field: 'excerpt', from: null, to: null, changed: false },
      ],
    });

    expect(changedFields(compared).map((field) => field.field)).toEqual(['title']);
  });
});

describe('what a restore would change (PP5.12)', () => {
  it('has nothing to put back when the words are the same', () => {
    expect(nothingToRestore(comparison())).toBe(true);
  });

  it('has nothing to put back when only the address differs, since a restore never moves it', () => {
    const compared = comparison({
      fields: [{ field: 'slug', from: 'pie', to: 'tart', changed: true }],
    });

    expect(nothingToRestore(compared)).toBe(true);
  });

  it('has something to put back when a field or a block differs', () => {
    expect(
      nothingToRestore(
        comparison({ fields: [{ field: 'excerpt', from: 'a', to: 'b', changed: true }] }),
      ),
    ).toBe(false);
    expect(nothingToRestore(comparison({ blocks: [change('added', 'New')] }))).toBe(false);
  });
});

describe('a block as the preview draws it (PP5.12)', () => {
  it('draws a paragraph as runs, with its marks and never a live link', () => {
    const block = {
      type: 'paragraph',
      content: [
        { type: 'text', text: 'Zest ' },
        { type: 'text', marks: [{ type: 'bold' }, { type: 'italic' }], text: 'first' },
        { type: 'text', marks: [{ type: 'link', attrs: { href: 'https://x.test/' } }], text: '.' },
      ],
    } as TopLevelBlock;

    expect(previewOf(block)).toEqual({
      kind: 'paragraph',
      runs: [
        { text: 'Zest ', bold: false, italic: false, link: false },
        { text: 'first', bold: true, italic: true, link: false },
        { text: '.', bold: false, italic: false, link: true },
      ],
    });
    expect(JSON.stringify(previewOf(block))).not.toContain('https://');
  });

  it('draws headings, lists, quotes, and callouts as words', () => {
    expect(
      previewOf({
        type: 'heading',
        attrs: { level: 3 },
        content: [{ type: 'text', text: 'Method' }],
      } as TopLevelBlock),
    ).toEqual({ kind: 'heading', level: 3, text: 'Method' });

    const list = previewOf({
      type: 'orderedList',
      attrs: { start: 4 },
      content: [
        {
          type: 'listItem',
          content: [
            { type: 'paragraph', content: [{ type: 'text', text: 'Roll' }] },
            {
              type: 'bulletList',
              content: [
                {
                  type: 'listItem',
                  content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Thin' }] }],
                },
              ],
            },
          ],
        },
      ],
    } as TopLevelBlock);
    expect(list).toEqual({
      kind: 'list',
      ordered: true,
      start: 4,
      items: [
        {
          runs: [{ text: 'Roll', bold: false, italic: false, link: false }],
          nested: {
            kind: 'list',
            ordered: false,
            start: 1,
            items: [
              { runs: [{ text: 'Thin', bold: false, italic: false, link: false }], nested: null },
            ],
          },
        },
      ],
    });

    expect(
      previewOf({ type: 'blockquote', content: [{ type: 'paragraph' }] } as TopLevelBlock),
    ).toEqual({ kind: 'quote', paragraphs: [[]] });
    expect(
      previewOf({
        type: 'callout',
        attrs: { kind: 'note' },
        content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Chill it.' }] }],
      } as TopLevelBlock),
    ).toEqual({
      kind: 'callout',
      label: 'Note',
      children: [
        {
          kind: 'paragraph',
          runs: [{ text: 'Chill it.', bold: false, italic: false, link: false }],
        },
      ],
    });
  });

  it('names a photo, a gallery, a video, a recipe card, and a divider', () => {
    const named = (block: unknown) => previewOf(block as TopLevelBlock);

    expect(named({ type: 'image', attrs: { mediaId: 'm', alt: 'A slice' } })).toEqual({
      kind: 'item',
      text: 'Photo: A slice',
    });
    expect(named({ type: 'image', attrs: { mediaId: 'm', alt: '' } })).toEqual({
      kind: 'item',
      text: 'Photo, with no description',
    });
    expect(
      named({
        type: 'gallery',
        attrs: {
          images: [
            { mediaId: 'a', alt: '' },
            { mediaId: 'b', alt: '' },
          ],
        },
      }),
    ).toEqual({ kind: 'item', text: 'Gallery of 2 photos' });
    expect(named({ type: 'video', attrs: { provider: 'vimeo', videoId: '1' } })).toEqual({
      kind: 'item',
      text: 'Video on Vimeo',
    });
    expect(named({ type: 'recipeCard', attrs: { recipeId: 'r' } })).toEqual({
      kind: 'item',
      text: 'Recipe card',
    });
    expect(named({ type: 'horizontalRule' })).toEqual({ kind: 'divider' });
  });

  it('names every kind of block in plain words', () => {
    const kinds = [
      { type: 'paragraph' },
      { type: 'heading', attrs: { level: 2 } },
      { type: 'heading', attrs: { level: 3 } },
      { type: 'bulletList', content: [] },
      { type: 'orderedList', attrs: { start: 1 }, content: [] },
      { type: 'blockquote', content: [] },
      { type: 'callout', attrs: { kind: 'tip' }, content: [] },
      { type: 'callout', attrs: { kind: 'note' }, content: [] },
      { type: 'image', attrs: { mediaId: 'm', alt: '' } },
      { type: 'gallery', attrs: { images: [] } },
      { type: 'video', attrs: { provider: 'youtube', videoId: 'v' } },
      { type: 'recipeCard', attrs: { recipeId: 'r' } },
      { type: 'horizontalRule' },
    ].map((block) => blockKind(block as TopLevelBlock));

    expect(kinds).toEqual([
      'Paragraph',
      'Heading',
      'Subheading',
      'Bulleted list',
      'Numbered list',
      'Quote',
      'Tip box',
      'Note box',
      'Photo',
      'Gallery',
      'Video',
      'Recipe card',
      'Divider',
    ]);
  });
});

describe('when a version was kept (PP5.12)', () => {
  const now = new Date(2026, 10, 27, 15, 0);
  const at = (year: number, month: number, day: number, hour: number, minute: number) =>
    new Date(year, month, day, hour, minute).toISOString();

  it('says today and yesterday, then the date, then the year when it is not this one', () => {
    expect(whenKept(at(2026, 10, 27, 10, 42), now, 'en-GB')).toBe('Today at 10:42');
    expect(whenKept(at(2026, 10, 26, 18, 5), now, 'en-GB')).toBe('Yesterday at 18:05');
    expect(whenKept(at(2026, 10, 2, 9, 30), now, 'en-GB')).toBe('2 November at 9:30');
    expect(whenKept(at(2025, 11, 31, 23, 59), now, 'en-GB')).toBe('31 December 2025 at 23:59');
  });
});

describe('how a changed block is named (PP5.12)', () => {
  const heading = {
    type: 'heading',
    attrs: { level: 2 },
    content: [{ type: 'text', text: 'Old' }],
  } as TopLevelBlock;
  const bold = {
    type: 'paragraph',
    content: [{ type: 'text', marks: [{ type: 'bold' }], text: 'Old' }],
  } as TopLevelBlock;

  it('names a change of kind as what it was and what it became', () => {
    expect(kindChange(p('Old'), heading)).toBe('Paragraph, now a heading');
    expect(kindChange(p('Old'), p('New'))).toBe('Paragraph');
  });

  it('tells a change of formatting alone from a change of words or kind', () => {
    expect(formattingOnly(p('Old'), bold)).toBe(true);
    expect(formattingOnly(p('Old'), p('New'))).toBe(false);
    expect(formattingOnly(p('Old'), heading)).toBe(false);
  });
});
