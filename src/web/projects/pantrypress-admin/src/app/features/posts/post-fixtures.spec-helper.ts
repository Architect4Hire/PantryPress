import type { BlockDocument } from '../../core/posts/block-document';
import type { PostDetail } from '../../core/posts/posts-client';

export const POST_ID = '5d1c9e2a-7b3f-4c6d-8e9f-0a1b2c3d4e5f';
export const ACCOUNT = '7f1f5c9a-1d2b-4c3d-9e4f-5a6b7c8d9e0f';

export function body(text: string): BlockDocument {
  return {
    version: 1,
    doc: { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text }] }] },
  } as BlockDocument;
}

/** A post's detail as the API answers it, with any field changed. */
export function postDetail(changes: Partial<PostDetail> = {}): PostDetail {
  return {
    id: POST_ID,
    version: 'AAAAAAAAB9A=',
    title: 'Apple pie',
    slug: 'apple-pie',
    excerpt: null,
    body: body('A deep-dish pie.'),
    authorId: ACCOUNT,
    authorName: 'Robin Baker',
    seoTitle: null,
    metaDescription: null,
    canonicalUrl: null,
    featuredImage: null,
    pinnableImage: null,
    status: 'draft',
    scheduledAt: null,
    firstPublishedAt: null,
    updatedOn: null,
    deletedAt: null,
    review: 'none',
    reviewNote: null,
    reviewChangedAt: null,
    categories: [],
    tags: [],
    createdAt: '2026-11-26T12:00:00Z',
    updatedAt: '2026-11-26T12:00:00Z',
    revision: null,
    ...changes,
  };
}
