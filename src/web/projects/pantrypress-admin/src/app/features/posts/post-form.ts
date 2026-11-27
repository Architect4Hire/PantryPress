import { BLOCK_DOCUMENT_VERSION, type BlockDocument } from '../../core/posts/block-document';
import type { PostContent, PostDetail } from '../../core/posts/posts-client';
import { sameJson } from './editor/same-json';

/**
 * A post's form as typed (POST-004): every field the editor screen shows. Text is kept as typed - a box left blank is
 * none - and the body is the editor's document. The byline is not a field here: a save sends back the one the post has
 * (PP5.6), and choosing another needs the members list only an Owner may read, which no screen offers yet.
 */
export interface PostFields {
  readonly title: string;
  readonly slug: string;
  readonly excerpt: string;
  readonly body: BlockDocument;
  readonly seoTitle: string;
  readonly metaDescription: string;
  readonly canonicalUrl: string;
  readonly categoryIds: readonly string[];
  readonly tagIds: readonly string[];
}

export type PostField = keyof PostFields;

export const POST_FIELDS: readonly PostField[] = [
  'title',
  'slug',
  'excerpt',
  'body',
  'seoTitle',
  'metaDescription',
  'canonicalUrl',
  'categoryIds',
  'tagIds',
];

/** A new post's body: one empty paragraph, as the editor starts. */
export const EMPTY_BODY: BlockDocument = {
  version: BLOCK_DOCUMENT_VERSION,
  doc: { type: 'doc', content: [{ type: 'paragraph' }] },
};

export const EMPTY_FIELDS: PostFields = {
  title: '',
  slug: '',
  excerpt: '',
  body: EMPTY_BODY,
  seoTitle: '',
  metaDescription: '',
  canonicalUrl: '',
  categoryIds: [],
  tagIds: [],
};

/**
 * The sizes the boxes take, from the server's `PostLimits` (PP5.3). The server's are the rule; these only keep a box from
 * taking more than it would accept. SEO title and description also carry what search results show (PP5.6's hand-off).
 */
export const POST_LIMITS = {
  title: 200,
  slug: 100,
  excerpt: 500,
  seoTitle: 100,
  metaDescription: 320,
  canonicalUrl: 2048,
  seoTitleShown: 60,
  metaDescriptionShown: 155,
} as const;

export function fieldsFrom(post: PostDetail): PostFields {
  return {
    title: post.title,
    slug: post.slug,
    excerpt: post.excerpt ?? '',
    body: post.body,
    seoTitle: post.seoTitle ?? '',
    metaDescription: post.metaDescription ?? '',
    canonicalUrl: post.canonicalUrl ?? '',
    categoryIds: post.categories.map((term) => term.id),
    tagIds: post.tags.map((term) => term.id),
  };
}

const blank = (text: string) => text.trim() === '';
const orNull = (text: string) => (blank(text) ? null : text);

/**
 * What a save sends: the whole post as the person sees it. A new post sends no address unless one was typed, so the
 * server makes it from the title; every save sends the byline it read back (PP5.6: a save without one clears it).
 */
export function contentOf(fields: PostFields, base: PostDetail | null): PostContent {
  // An address and a link are never words: white space around them is dropped, and a box left blank on a saved post
  // keeps the address it has (null), rather than sending one the server can only refuse.
  return {
    title: fields.title,
    slug: orNull(fields.slug.trim()),
    excerpt: orNull(fields.excerpt),
    body: fields.body,
    authorId: base?.authorId ?? null,
    seoTitle: orNull(fields.seoTitle),
    metaDescription: orNull(fields.metaDescription),
    canonicalUrl: orNull(fields.canonicalUrl.trim()),
    categoryIds: [...fields.categoryIds],
    tagIds: [...fields.tagIds],
  };
}

export function sameField(field: PostField, left: PostFields, right: PostFields): boolean {
  return sameJson(left[field], right[field]);
}

/** The fields that differ between two forms. */
export function changedFields(left: PostFields, right: PostFields): PostField[] {
  return POST_FIELDS.filter((field) => !sameField(field, left, right));
}

/**
 * Whether the form holds anything the saved post does not, as a save would send it: an address or a link with white
 * space round it is the same one, and a blank address keeps the post's (`contentOf`).
 */
export function differsFrom(fields: PostFields, base: PostDetail): boolean {
  const slug = fields.slug.trim();
  const sent = {
    ...fields,
    slug: slug === '' ? base.slug : slug,
    canonicalUrl: fields.canonicalUrl.trim(),
  };
  return changedFields(sent, fieldsFrom(base)).length > 0;
}

/** The newer copy, with the person's own edits of the named fields kept over it. */
export function withFields(
  latest: PostFields,
  mine: PostFields,
  fields: Iterable<PostField>,
): PostFields {
  const merged: Record<string, unknown> = { ...latest };
  for (const field of fields) {
    merged[field] = mine[field];
  }
  return merged as unknown as PostFields;
}

/** A form read back from a draft kept on this device, or null when it is not one. */
export function restoreFields(value: Readonly<Record<string, unknown>>): PostFields | null {
  const text = (name: string) => typeof value[name] === 'string';
  const ids = (name: string) =>
    Array.isArray(value[name]) && (value[name] as unknown[]).every((id) => typeof id === 'string');
  const body = value['body'];
  const bodyOk =
    typeof body === 'object' &&
    body !== null &&
    (body as Record<string, unknown>)['version'] === BLOCK_DOCUMENT_VERSION;
  const ok =
    ['title', 'slug', 'excerpt', 'seoTitle', 'metaDescription', 'canonicalUrl'].every(text) &&
    ids('categoryIds') &&
    ids('tagIds') &&
    bodyOk;
  return ok ? (value as unknown as PostFields) : null;
}

export function fieldsOf(names: readonly string[]): PostField[] {
  return names.filter((name): name is PostField =>
    (POST_FIELDS as readonly string[]).includes(name),
  );
}

/** Where a refusal's field errors go: a box on this screen, or a list for anything that has no box here. */
export interface PlacedErrors {
  readonly slots: Readonly<Partial<Record<PostField, string>>>;
  readonly elsewhere: readonly string[];
}

/**
 * Places the server's errors, keyed by JSON path (`title`, `content.slug`, `body.doc.content[2].attrs.href`,
 * `categoryIds[1]`), on the box each is about. A body error goes under the editor, whatever block it names; one about a
 * field this screen has no box for (the byline) is listed on its own.
 */
export function placeErrors(errors: Readonly<Record<string, readonly string[]>>): PlacedErrors {
  const slots: Partial<Record<PostField, string>> = {};
  const elsewhere: string[] = [];
  for (const [path, messages] of Object.entries(errors)) {
    const message = messages[0];
    if (message === undefined) {
      continue;
    }
    const field = path.replace(/^content\./, '').split(/[.[]/, 1)[0];
    if ((POST_FIELDS as readonly string[]).includes(field)) {
      slots[field as PostField] ??= message;
    } else {
      elsewhere.push(message);
    }
  }
  return { slots, elsewhere };
}
