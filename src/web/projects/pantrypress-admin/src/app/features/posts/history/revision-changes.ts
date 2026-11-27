import type {
  ListNode,
  ParagraphNode,
  TextNode,
  TopLevelBlock,
} from '../../../core/posts/block-document';
import type {
  PostBlockChange,
  PostComparedField,
  PostFieldComparison,
  PostRevisionComparison,
} from '../../../core/posts/posts-client';

/**
 * A post's history as the screen shows it (POST-003, PP5.12): pure, so every rule here is tested without a browser.
 *
 * The server compares block by block and reports a block edited in place as one `removed` and one `added` (PP5.4). A
 * person reads that as one change, so a run of removed blocks met at once by a run of added ones is paired, in order,
 * into changed blocks; what is left over stays added or removed. Runs of blocks that did not change fold into one row.
 */

/** One run of text as the preview draws it: never a live link, since a preview is for reading, not leaving. */
export interface PreviewRun {
  readonly text: string;
  readonly bold: boolean;
  readonly italic: boolean;
  readonly link: boolean;
}

export interface PreviewListItem {
  readonly runs: readonly PreviewRun[];
  readonly nested: PreviewList | null;
}

export interface PreviewList {
  readonly kind: 'list';
  readonly ordered: boolean;
  readonly start: number;
  readonly items: readonly PreviewListItem[];
}

/**
 * A block as the history preview draws it: only what a person reads, so the template needs no knowledge of the
 * editor's node shapes, and nothing it holds is ever HTML.
 */
export type PreviewBlock =
  | { readonly kind: 'paragraph'; readonly runs: readonly PreviewRun[] }
  | { readonly kind: 'heading'; readonly level: 2 | 3; readonly text: string }
  | PreviewList
  | { readonly kind: 'quote'; readonly paragraphs: readonly (readonly PreviewRun[])[] }
  | { readonly kind: 'callout'; readonly label: string; readonly children: readonly PreviewBlock[] }
  | { readonly kind: 'item'; readonly text: string }
  | { readonly kind: 'divider' };

/** A row of the body's changes. */
export type ChangeRow =
  | { readonly kind: 'unchanged'; readonly blocks: readonly TopLevelBlock[] }
  | { readonly kind: 'added'; readonly block: TopLevelBlock }
  | { readonly kind: 'removed'; readonly block: TopLevelBlock }
  | { readonly kind: 'changed'; readonly before: TopLevelBlock; readonly after: TopLevelBlock };

/** The body's changes as rows: removed runs paired with the added runs that follow them, unchanged runs folded. */
export function changeRows(blocks: readonly PostBlockChange[]): readonly ChangeRow[] {
  const rows: ChangeRow[] = [];
  let i = 0;
  while (i < blocks.length) {
    const kind = blocks[i].kind;
    if (kind === 'unchanged') {
      const run: TopLevelBlock[] = [];
      while (i < blocks.length && blocks[i].kind === 'unchanged') {
        run.push(blocks[i].block);
        i++;
      }
      rows.push({ kind: 'unchanged', blocks: run });
      continue;
    }
    if (kind === 'added') {
      rows.push({ kind: 'added', block: blocks[i].block });
      i++;
      continue;
    }
    const removed: TopLevelBlock[] = [];
    while (i < blocks.length && blocks[i].kind === 'removed') {
      removed.push(blocks[i].block);
      i++;
    }
    const added: TopLevelBlock[] = [];
    while (i < blocks.length && blocks[i].kind === 'added') {
      added.push(blocks[i].block);
      i++;
    }
    const paired = Math.min(removed.length, added.length);
    for (let p = 0; p < paired; p++) {
      rows.push({ kind: 'changed', before: removed[p], after: added[p] });
    }
    for (const block of removed.slice(paired)) {
      rows.push({ kind: 'removed', block });
    }
    for (const block of added.slice(paired)) {
      rows.push({ kind: 'added', block });
    }
  }
  return rows;
}

/** Whether two versions say exactly the same thing, address aside: there is then nothing to put back. */
export function nothingToRestore(comparison: PostRevisionComparison): boolean {
  return (
    comparison.blocks.every((block) => block.kind === 'unchanged') &&
    comparison.fields.every((field) => !field.changed || field.field === 'slug')
  );
}

/** The fields that differ, in the server's fixed order. */
export function changedFields(comparison: PostRevisionComparison): readonly PostFieldComparison[] {
  return comparison.fields.filter((field) => field.changed);
}

/** Each field's name as the editor's sidebar calls it. */
export const FIELD_LABELS: Readonly<Record<PostComparedField, string>> = {
  title: 'Title',
  slug: 'Web address',
  excerpt: 'Excerpt',
  'seo-title': 'Search title',
  'meta-description': 'Search description',
  'canonical-url': 'Original address',
};

/** A block's kind in plain words, for its accessible name and for a row that changed what kind of block it is. */
export function blockKind(block: TopLevelBlock): string {
  switch (block.type) {
    case 'paragraph':
      return 'Paragraph';
    case 'heading':
      return block.attrs.level === 2 ? 'Heading' : 'Subheading';
    case 'bulletList':
      return 'Bulleted list';
    case 'orderedList':
      return 'Numbered list';
    case 'blockquote':
      return 'Quote';
    case 'callout':
      return block.attrs.kind === 'tip' ? 'Tip box' : 'Note box';
    case 'image':
      return 'Photo';
    case 'gallery':
      return 'Gallery';
    case 'video':
      return 'Video';
    case 'recipeCard':
      return 'Recipe card';
    case 'horizontalRule':
      return 'Divider';
  }
}

/** A row of unchanged blocks, counted in the blogger's words: parts of the post, never "blocks". */
export function unchangedSummary(count: number): string {
  return count === 1 ? '1 part unchanged' : `${count} parts unchanged`;
}

/** What a changed row is called: its kind, and what it became when that changed too ("Paragraph, now a heading"). */
export function kindChange(before: TopLevelBlock, after: TopLevelBlock): string {
  const was = blockKind(before);
  const is = blockKind(after);
  return was === is ? is : `${was}, now a ${is.toLocaleLowerCase()}`;
}

/**
 * Whether two blocks read the same and differ only in bold, italic, or a link: a change the preview shows in type alone,
 * so the row says it in words as well (WCAG 1.3.1).
 */
export function formattingOnly(before: TopLevelBlock, after: TopLevelBlock): boolean {
  return before.type === after.type && plainText(previewOf(before)) === plainText(previewOf(after));
}

/** Between the parts of a block's plain text: a paragraph never holds a line break (content.md). */
const SEP = String.fromCharCode(10);

/** What a preview says, with its formatting dropped. */
function plainText(block: PreviewBlock): string {
  switch (block.kind) {
    case 'paragraph':
      return runsText(block.runs);
    case 'heading':
      return block.text;
    // Parts are joined with a character no run of text holds, so two lists that only break differently still differ.
    case 'list':
      return block.items
        .map((item) => runsText(item.runs) + (item.nested ? SEP + plainText(item.nested) : ''))
        .join(SEP);
    case 'quote':
      return block.paragraphs.map(runsText).join(SEP);
    case 'callout':
      return block.label + SEP + block.children.map(plainText).join(SEP);
    case 'item':
      return block.text;
    case 'divider':
      return '';
  }
}

function runsText(runs: readonly PreviewRun[]): string {
  return runs.map((run) => run.text).join('');
}

/** What a block holds, as the preview draws it. Reads defensively: anything missing is drawn as empty. */
export function previewOf(block: TopLevelBlock): PreviewBlock {
  switch (block.type) {
    case 'paragraph':
      return { kind: 'paragraph', runs: runsOf(block) };
    case 'heading':
      return {
        kind: 'heading',
        level: block.attrs?.level === 3 ? 3 : 2,
        text: (block.content ?? []).map((run) => run.text).join(''),
      };
    case 'bulletList':
    case 'orderedList':
      return listOf(block);
    case 'blockquote':
      return { kind: 'quote', paragraphs: (block.content ?? []).map(runsOf) };
    case 'callout':
      return {
        kind: 'callout',
        label: block.attrs?.kind === 'note' ? 'Note' : 'Tip',
        children: (block.content ?? []).map((child) =>
          child.type === 'paragraph' ? { kind: 'paragraph', runs: runsOf(child) } : listOf(child),
        ),
      };
    case 'image': {
      const alt = block.attrs?.alt?.trim() ?? '';
      return { kind: 'item', text: alt === '' ? 'Photo, with no description' : `Photo: ${alt}` };
    }
    case 'gallery': {
      const count = block.attrs?.images?.length ?? 0;
      return { kind: 'item', text: `Gallery of ${count} photos` };
    }
    case 'video':
      return {
        kind: 'item',
        text: block.attrs?.provider === 'vimeo' ? 'Video on Vimeo' : 'Video on YouTube',
      };
    case 'recipeCard':
      return { kind: 'item', text: 'Recipe card' };
    case 'horizontalRule':
      return { kind: 'divider' };
  }
}

function runsOf(paragraph: ParagraphNode): readonly PreviewRun[] {
  return (paragraph.content ?? []).map((run: TextNode) => {
    const marks = (run.marks ?? []).map((mark) => mark.type);
    return {
      text: run.text,
      bold: marks.includes('bold'),
      italic: marks.includes('italic'),
      link: marks.includes('link'),
    };
  });
}

function listOf(list: ListNode): PreviewList {
  return {
    kind: 'list',
    ordered: list.type === 'orderedList',
    start: list.type === 'orderedList' ? (list.attrs?.start ?? 1) : 1,
    items: (list.content ?? []).map((item) => {
      const [paragraph, nested] = item.content ?? [];
      return {
        runs: paragraph === undefined ? [] : runsOf(paragraph),
        nested: nested === undefined ? null : listOf(nested),
      };
    }),
  };
}

/**
 * When a version was kept, in the reader's own time and words: "Today at 10:42", "Yesterday at 18:05", "27 November at
 * 09:30", with the year only when it is not this one.
 */
export function whenKept(at: string, now: Date = new Date(), locale?: string): string {
  const date = new Date(at);
  const time = new Intl.DateTimeFormat(locale, { hour: 'numeric', minute: '2-digit' }).format(date);
  const day = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
  const days = Math.round((day(now) - day(date)) / 86_400_000);
  if (days === 0) {
    return `Today at ${time}`;
  }
  if (days === 1) {
    return `Yesterday at ${time}`;
  }
  const options: Intl.DateTimeFormatOptions =
    date.getFullYear() === now.getFullYear()
      ? { day: 'numeric', month: 'long' }
      : { day: 'numeric', month: 'long', year: 'numeric' };
  return `${new Intl.DateTimeFormat(locale, options).format(date)} at ${time}`;
}
