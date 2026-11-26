import {
  BLOCK_DOCUMENT_VERSION,
  BLOCK_TYPES,
  MARK_TYPES,
  type BlockDocument,
  type CalloutNode,
  type HeadingNode,
  type LinkMark,
  type ListItemNode,
  type ParagraphNode,
  type TextNode,
  type VideoNode,
} from './block-document';
import { EVERY_BLOCK } from './block-document.examples';

interface Walked {
  readonly type: string;
  readonly content?: readonly Walked[];
  readonly marks?: readonly { readonly type: string }[];
}

function namesIn(node: Walked, nodes: Set<string>, marks: Set<string>): void {
  nodes.add(node.type);
  node.marks?.forEach((mark) => marks.add(mark.type));
  node.content?.forEach((child) => namesIn(child, nodes, marks));
}

describe('the block document (PP5.2)', () => {
  it('has an example that holds every node and every mark', () => {
    const nodes = new Set<string>();
    const marks = new Set<string>();
    namesIn(EVERY_BLOCK.doc, nodes, marks);

    expect(EVERY_BLOCK.version).toBe(BLOCK_DOCUMENT_VERSION);
    expect([...nodes].sort()).toEqual([...BLOCK_TYPES].sort());
    expect([...marks].sort()).toEqual([...MARK_TYPES].sort());
  });

  it('types only the canonical form', () => {
    // Each line below is a document the server refuses; the compiler refuses it first. One line each, so that the
    // directive sits right above the error.
    // prettier-ignore
    // @ts-expect-error marks are listed in schema order: link, bold, italic.
    const italicFirst: TextNode = { type: 'text', marks: [{ type: 'italic' }, { type: 'bold' }], text: 'x' };
    // prettier-ignore
    // @ts-expect-error a mark is listed once.
    const boldTwice: TextNode = { type: 'text', marks: [{ type: 'bold' }, { type: 'bold' }], text: 'x' };
    // prettier-ignore
    // @ts-expect-error the title is the page's only level 1.
    const levelOne: HeadingNode = { type: 'heading', attrs: { level: 1 } };
    // prettier-ignore
    // @ts-expect-error a heading's text takes no marks.
    const boldHeading: HeadingNode = { type: 'heading', attrs: { level: 2 }, content: [{ type: 'text', marks: [{ type: 'bold' }], text: 'x' }] };
    // prettier-ignore
    // @ts-expect-error a callout holds paragraphs and lists, never a recipe card.
    const cardInCallout: CalloutNode = { type: 'callout', attrs: { kind: 'tip' }, content: [{ type: 'recipeCard', attrs: { recipeId: 'x' } }] };
    // prettier-ignore
    // @ts-expect-error a list item starts with its paragraph.
    const listFirst: ListItemNode = { type: 'listItem', content: [{ type: 'bulletList', content: [{ type: 'listItem', content: [{ type: 'paragraph' }] }] }] };
    // prettier-ignore
    // @ts-expect-error a document holds at least one block.
    const empty: BlockDocument = { version: 1, doc: { type: 'doc', content: [] } };
    // prettier-ignore
    // @ts-expect-error the set of blocks is closed.
    const unknown: BlockDocument = { version: 1, doc: { type: 'doc', content: [{ type: 'iframe' }] } };
    // prettier-ignore
    // @ts-expect-error the set of marks is closed.
    const underline: TextNode = { type: 'text', marks: [{ type: 'underline' }], text: 'x' };
    // prettier-ignore
    // @ts-expect-error a link is an href and nothing else.
    const blankTarget: LinkMark = { type: 'link', attrs: { href: 'https://example.com/', target: '_blank' } };
    // prettier-ignore
    // @ts-expect-error a mark list is never empty; it is left out.
    const noMarks: TextNode = { type: 'text', marks: [], text: 'x' };
    // prettier-ignore
    // @ts-expect-error an empty paragraph leaves content out.
    const emptyContent: ParagraphNode = { type: 'paragraph', content: [] };
    // prettier-ignore
    // @ts-expect-error a list item holds one paragraph, then at most a list.
    const twoParagraphs: ListItemNode = { type: 'listItem', content: [{ type: 'paragraph' }, { type: 'paragraph' }] };
    // prettier-ignore
    // @ts-expect-error a recipe card stands at the top level only.
    const cardInList: ListItemNode = { type: 'listItem', content: [{ type: 'paragraph' }, { type: 'recipeCard', attrs: { recipeId: 'x' } }] };
    // prettier-ignore
    // @ts-expect-error the callout kinds are tip and note.
    const warning: CalloutNode = { type: 'callout', attrs: { kind: 'warning' }, content: [{ type: 'paragraph' }] };
    // prettier-ignore
    // @ts-expect-error the video hosts are YouTube and Vimeo.
    const dailymotion: VideoNode = { type: 'video', attrs: { provider: 'dailymotion', videoId: 'x7tgad0' } };
    // prettier-ignore
    // @ts-expect-error a video is a host and an id, never an address.
    const byUrl: VideoNode = { type: 'video', attrs: { provider: 'youtube', videoId: 'x', url: 'https://evil.example/' } };

    expect([
      italicFirst,
      boldTwice,
      levelOne,
      boldHeading,
      cardInCallout,
      listFirst,
      empty,
      unknown,
      underline,
      blankTarget,
      noMarks,
      emptyContent,
      twoParagraphs,
      cardInList,
      warning,
      dailymotion,
      byUrl,
    ]).toHaveLength(17);
  });
});
