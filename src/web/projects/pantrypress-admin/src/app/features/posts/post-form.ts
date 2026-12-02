import { BLOCK_DOCUMENT_VERSION, type BlockDocument } from '../../core/posts/block-document';
import type { PostContent, PostDetail, PostImage } from '../../core/posts/posts-client';
import { sameJson } from './editor/same-json';

/**
 * A post's form as typed (POST-004): every field the editor screen shows. Text is kept as typed - a box left blank is
 * none - and the body is the editor's document. `authorId` is the byline the editor holds (PP5.20): the account a post
 * is by, or `''` for nobody, which is how an Owner or Editor's picker says "No one yet" and how a new post goes out
 * with none. An Author's screen offers no choice, so their form carries the byline the post already has. The featured and
 * pinnable images (PP6.1b) have no box until the photo library arrives: the form carries them as read, so a save keeps
 * them, and a draft kept on this device keeps them too.
 */
export interface PostFields {
  readonly title: string;
  readonly slug: string;
  readonly excerpt: string;
  readonly body: BlockDocument;
  readonly authorId: string;
  readonly seoTitle: string;
  readonly metaDescription: string;
  readonly canonicalUrl: string;
  readonly featuredImage: PostImage | null;
  readonly pinnableImage: PostImage | null;
  readonly categoryIds: readonly string[];
  readonly tagIds: readonly string[];
}

export type PostField = keyof PostFields;

export const POST_FIELDS: readonly PostField[] = [
  'title',
  'slug',
  'excerpt',
  'body',
  'authorId',
  'seoTitle',
  'metaDescription',
  'canonicalUrl',
  'featuredImage',
  'pinnableImage',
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
  authorId: '',
  seoTitle: '',
  metaDescription: '',
  canonicalUrl: '',
  featuredImage: null,
  pinnableImage: null,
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
    authorId: post.authorId ?? '',
    seoTitle: post.seoTitle ?? '',
    metaDescription: post.metaDescription ?? '',
    canonicalUrl: post.canonicalUrl ?? '',
    featuredImage: post.featuredImage,
    pinnableImage: post.pinnableImage,
    categoryIds: post.categories.map((term) => term.id),
    tagIds: post.tags.map((term) => term.id),
  };
}

const blank = (text: string) => text.trim() === '';
const orNull = (text: string) => (blank(text) ? null : text);

/**
 * What a save sends: the whole post as the person sees it. A new post sends no address unless one was typed, so the
 * server makes it from the title; every save sends the byline the form holds (PP5.6: a save without one clears it), so
 * a new post with none - which is every new post, since no picker names one before the post exists - is the caller's.
 */
export function contentOf(fields: PostFields): PostContent {
  // An address and a link are never words: white space around them is dropped, and a box left blank on a saved post
  // keeps the address it has (null), rather than sending one the server can only refuse.
  return {
    title: fields.title,
    slug: orNull(fields.slug.trim()),
    excerpt: orNull(fields.excerpt),
    body: fields.body,
    authorId: fields.authorId === '' ? null : fields.authorId,
    seoTitle: orNull(fields.seoTitle),
    metaDescription: orNull(fields.metaDescription),
    canonicalUrl: orNull(fields.canonicalUrl.trim()),
    featuredImage: fields.featuredImage,
    pinnableImage: fields.pinnableImage,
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

/** Fields the screen has no box for yet (PP6.1b): their refusals are listed apart, never in a slot nothing shows. */
const BOXLESS: readonly string[] = ['featuredImage', 'pinnableImage'];

/** A post with neither image: a new one, or one read before images existed. */
export const NO_IMAGES: Pick<PostFields, 'featuredImage' | 'pinnableImage'> = {
  featuredImage: null,
  pinnableImage: null,
};

/** The images `post` holds, as a kept draft with none takes them. */
export function imagesOf(post: PostDetail): Pick<PostFields, 'featuredImage' | 'pinnableImage'> {
  return { featuredImage: post.featuredImage, pinnableImage: post.pinnableImage };
}

/**
 * A form read back from a draft kept on this device, or null when it is not one. A draft kept before the byline was a
 * field of its own (PP5.20) holds no `authorId`, so `author` - the byline the post itself has - is used for it: the
 * post keeps the writer it had, and nobody's writing is thrown away over a field they never chose. A draft kept before
 * the images (PP6.1b) holds neither, so the post's own `images` are used, for the same reason: a save leaving one out
 * would clear it.
 */
export function restoreFields(
  value: Readonly<Record<string, unknown>>,
  author: string,
  images: Pick<PostFields, 'featuredImage' | 'pinnableImage'> = NO_IMAGES,
): PostFields | null {
  const text = (name: string) => typeof value[name] === 'string';
  const ids = (name: string) =>
    Array.isArray(value[name]) && (value[name] as unknown[]).every((id) => typeof id === 'string');
  const body = value['body'];
  const bodyOk =
    typeof body === 'object' &&
    body !== null &&
    (body as Record<string, unknown>)['version'] === BLOCK_DOCUMENT_VERSION;
  const kept = value['authorId'];
  const image = (name: 'featuredImage' | 'pinnableImage') => {
    const held = value[name];
    if (held === undefined) {
      return images[name];
    }
    if (held === null) {
      return null;
    }
    const record = held as Record<string, unknown>;
    return typeof held === 'object' &&
      typeof record['mediaId'] === 'string' &&
      typeof record['alt'] === 'string'
      ? { mediaId: record['mediaId'], alt: record['alt'] }
      : undefined;
  };
  const featuredImage = image('featuredImage');
  const pinnableImage = image('pinnableImage');
  const ok =
    ['title', 'slug', 'excerpt', 'seoTitle', 'metaDescription', 'canonicalUrl'].every(text) &&
    ids('categoryIds') &&
    ids('tagIds') &&
    bodyOk &&
    (kept === undefined || typeof kept === 'string') &&
    featuredImage !== undefined &&
    pinnableImage !== undefined;
  return ok
    ? ({
        ...value,
        authorId: typeof kept === 'string' ? kept : author,
        featuredImage,
        pinnableImage,
      } as unknown as PostFields)
    : null;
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
 * field with no box of its own is listed apart. A byline refusal is a field here (PP5.20), and the editor shows it
 * beside the picker, or - for an Author, who is offered none - beside the sentence that says who the post is by. The
 * featured and pinnable images have no box until the photo library arrives (PP6.9), so a refusal of one is listed apart.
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
    if ((POST_FIELDS as readonly string[]).includes(field) && !BOXLESS.includes(field)) {
      slots[field as PostField] ??= message;
    } else {
      elsewhere.push(message);
    }
  }
  return { slots, elsewhere };
}
