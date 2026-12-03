import { TestBed } from '@angular/core/testing';
import { ApiClient, ApiReadOptions, ApiWriteOptions } from '../api/api-client';
import { ApiPath } from '../api/api-path';
import { ApiResult } from '../api/api-problem';
import {
  PostContent,
  PostsClient,
  readPostAuthorPage,
  readPostChanged,
  readPostDetail,
  readPostPublished,
  readPostReadiness,
  readPostRevisionComparison,
  readPostRevisionPage,
  readPostRevisionRestored,
  readPostScheduled,
  readPostSummaryPage,
  readPostTermPage,
} from './posts-client';

const DETAIL = {
  id: '5d1c9e2a-7b3f-4c6d-8e9f-0a1b2c3d4e5f',
  version: 'AAAAAAAAB9A=',
  title: 'Apple pie',
  slug: 'apple-pie',
  excerpt: 'A pie.',
  body: { version: 1, doc: { type: 'doc', content: [{ type: 'paragraph' }] } },
  authorId: '7f1f5c9a-1d2b-4c3d-9e4f-5a6b7c8d9e0f',
  authorName: 'Robin Baker',
  seoTitle: null,
  metaDescription: 'Pie, explained.',
  canonicalUrl: null,
  featuredImage: { mediaId: '3c2b1a09-0000-4000-8000-00000000f00d', alt: ' A slice, café-style ' },
  pinnableImage: null,
  status: 'draft',
  scheduledAt: null,
  firstPublishedAt: null,
  updatedOn: null,
  deletedAt: null,
  review: 'none',
  reviewNote: null,
  reviewChangedAt: null,
  categories: [{ id: 'c1', name: 'Dessert', slug: 'dessert' }],
  tags: [],
  createdAt: '2026-11-26T12:00:00Z',
  // What SQL Server's datetimeoffset gives: seven fractional digits.
  updatedAt: '2026-11-26T12:30:00.1234567+00:00',
  // A plain GUID string, as every admin id is (PP5.12 retired the typed id's object).
  revision: {
    id: '9b8c7d6e-0000-4000-8000-000000000001',
    number: 3,
    at: '2026-11-26T12:30:00Z',
    outcome: 'coalesced',
  },
};

const CONTENT: PostContent = {
  title: 'Apple pie',
  slug: null,
  excerpt: null,
  body: { version: 1, doc: { type: 'doc', content: [{ type: 'paragraph' }] } },
  authorId: null,
  seoTitle: null,
  metaDescription: null,
  canonicalUrl: null,
  featuredImage: null,
  pinnableImage: null,
  categoryIds: [],
  tagIds: [],
};

class FakeApi {
  readonly calls: { method: string; path: ApiPath; options: ApiWriteOptions }[] = [];
  answer: ApiResult<unknown> = { ok: true, status: 200, value: null };
  get = (path: ApiPath, options: ApiReadOptions = {}) => this.take('GET', path, options);
  post = (path: ApiPath, options: ApiWriteOptions = {}) => this.take('POST', path, options);
  put = (path: ApiPath, options: ApiWriteOptions = {}) => this.take('PUT', path, options);
  delete = (path: ApiPath, options: ApiWriteOptions = {}) => this.take('DELETE', path, options);
  private take(method: string, path: ApiPath, options: ApiWriteOptions) {
    this.calls.push({ method, path, options });
    return Promise.resolve(this.answer);
  }
}

describe('PostsClient (PP5.11)', () => {
  let api: FakeApi;
  let client: PostsClient;

  beforeEach(() => {
    api = new FakeApi();
    TestBed.configureTestingModule({ providers: [{ provide: ApiClient, useValue: api }] });
    client = TestBed.inject(PostsClient);
  });

  it('lists a page, sending only the options given', async () => {
    api.answer = { ok: true, status: 200, value: { items: [], nextCursor: null } };
    await client.list('apple-pie', { cursor: 'c1', search: '', mine: true, status: 'draft' });

    expect(api.calls[0]).toEqual({
      method: 'GET',
      path: 'sites/apple-pie/posts',
      options: { query: { mine: true, cursor: 'c1', status: 'draft' } },
    });
  });

  // The trash and a reviewer's queue are the two the post list newly asks for (PP5.18, PP5.22).
  it('asks for the trash, a reviewer’s queue, and a search', async () => {
    api.answer = { ok: true, status: 200, value: { items: [], nextCursor: null } };
    await client.list('apple-pie', { deleted: true, search: 'lemon' });
    await client.list('apple-pie', { review: 'submitted' });
    await client.list('apple-pie', { deleted: false });

    expect(api.calls.map((call) => call.options)).toEqual([
      { query: { deleted: true, search: 'lemon' } },
      { query: { review: 'submitted' } },
      { query: { deleted: false } },
    ]);
  });

  it('deletes a post with a key, and reads its 204 as nothing', async () => {
    api.answer = { ok: true, status: 204, value: undefined };
    const gone = await client.delete('apple-pie', DETAIL.id, 'k-del');

    expect(gone).toEqual({ ok: true, status: 204, value: undefined });
    expect(api.calls[0]).toEqual({
      method: 'DELETE',
      path: `sites/apple-pie/posts/${DETAIL.id}`,
      options: { idempotencyKey: 'k-del' },
    });
  });

  it('creates with a key, and saves with the version it read', async () => {
    api.answer = { ok: true, status: 201, value: DETAIL };
    const created = await client.create('apple-pie', CONTENT, 'k1');
    await client.update('apple-pie', DETAIL.id, DETAIL.version, CONTENT, 'k2');

    expect(created.ok).toBe(true);
    expect(api.calls).toEqual([
      {
        method: 'POST',
        path: 'sites/apple-pie/posts',
        options: { body: CONTENT, idempotencyKey: 'k1' },
      },
      {
        method: 'PUT',
        path: `sites/apple-pie/posts/${DETAIL.id}`,
        options: { body: { version: DETAIL.version, content: CONTENT }, idempotencyKey: 'k2' },
      },
    ]);
  });

  it('reads every category page by page, and adds a word by name alone', async () => {
    api.answer = {
      ok: true,
      status: 200,
      value: {
        items: [
          { id: 't1', version: 'v', kind: 'tag', name: 'Fall', slug: 'fall', description: null },
        ],
        nextCursor: null,
      },
    };
    const all = await client.allTerms('apple-pie', 'tag');
    api.answer = {
      ok: true,
      status: 201,
      value: {
        id: 'c9',
        version: 'v',
        kind: 'category',
        name: 'Pies',
        slug: 'pies',
        description: null,
      },
    };
    await client.createTerm('apple-pie', 'category', 'Pies', 'k3');

    expect(all).toEqual({
      ok: true,
      status: 200,
      value: [expect.objectContaining({ name: 'Fall' })],
    });
    expect(api.calls.map((call) => [call.method, call.path])).toEqual([
      ['GET', 'sites/apple-pie/tags'],
      ['POST', 'sites/apple-pie/categories'],
    ]);
    expect(api.calls[1].options).toEqual({
      body: { name: 'Pies', slug: null, description: null },
      idempotencyKey: 'k3',
    });
  });

  it('reads everyone a post may be by, page after page (PP5.19)', async () => {
    const pages: ApiResult<unknown>[] = [
      {
        ok: true,
        status: 200,
        value: { items: [{ id: 'a1', name: 'Robin Baker' }], nextCursor: 'next' },
      },
      { ok: true, status: 200, value: { items: [{ id: 'a2', name: null }], nextCursor: null } },
    ];
    api.get = (path: ApiPath, options: ApiReadOptions = {}) => {
      api.calls.push({ method: 'GET', path, options });
      return Promise.resolve(pages.shift() ?? { ok: true, status: 200, value: null });
    };

    expect(await client.allPostAuthors('apple-pie')).toEqual({
      ok: true,
      status: 200,
      value: [
        { id: 'a1', name: 'Robin Baker' },
        { id: 'a2', name: null },
      ],
    });
    expect(api.calls).toEqual([
      { method: 'GET', path: 'sites/apple-pie/post-authors', options: { query: { limit: 100 } } },
      {
        method: 'GET',
        path: 'sites/apple-pie/post-authors',
        options: { query: { limit: 100, cursor: 'next' } },
      },
    ]);
  });

  it('answers a page of writers it cannot read as unexpected, and gives up a failed page', async () => {
    api.answer = { ok: true, status: 200, value: { items: [{ id: 'a1', name: 7 }] } };
    expect(await client.allPostAuthors('apple-pie')).toEqual({
      ok: false,
      problem: expect.objectContaining({ code: 'unexpected-error' }),
    });

    api.answer = { ok: false, problem: { status: 403, code: 'site-role-required', title: 'No.' } };
    expect(await client.allPostAuthors('apple-pie')).toEqual({
      ok: false,
      problem: expect.objectContaining({ code: 'site-role-required' }),
    });
  });

  // PP5.14: a post published and on its way to readers reads as such, not as a body the client cannot read.
  it('reads every status the API answers, publishing included', async () => {
    for (const status of ['draft', 'scheduled', 'published', 'unpublished', 'publishing']) {
      api.answer = { ok: true, status: 200, value: { ...DETAIL, status } };

      expect(await client.get('apple-pie', DETAIL.id)).toEqual(
        expect.objectContaining({ ok: true, value: expect.objectContaining({ status }) }),
      );
    }
  });

  it('answers an unreadable body as unexpected', async () => {
    api.answer = { ok: true, status: 200, value: { ...DETAIL, status: 'live' } };

    expect(await client.get('apple-pie', DETAIL.id)).toEqual({
      ok: false,
      problem: expect.objectContaining({ code: 'unexpected-error', status: 200 }),
    });
  });
});

describe('reading posts', () => {
  it('reads a detail field by field, with what its save kept', () => {
    expect(readPostDetail(DETAIL)).toEqual({
      ...DETAIL,
      revision: {
        id: '9b8c7d6e-0000-4000-8000-000000000001',
        number: 3,
        at: '2026-11-26T12:30:00Z',
        outcome: 'coalesced',
      },
    });
    expect(readPostDetail({ ...DETAIL, revision: null })?.revision).toBeNull();
  });

  // PP5.15: a post's "Updated on" date reads when there is one, and as none when the answer leaves it out.
  it('reads an updated-on date, and none when it is missing', () => {
    expect(readPostDetail({ ...DETAIL, updatedOn: '2026-11-28T09:00:00Z' })?.updatedOn).toBe(
      '2026-11-28T09:00:00Z',
    );
    const without: Record<string, unknown> = { ...DETAIL };
    delete without['updatedOn'];
    expect(readPostDetail(without)?.updatedOn).toBeNull();
  });

  // PP5.19: whose post it is, by name when they have set one, and as none when they have not.
  it('reads an author with a name, with none, and no author at all', () => {
    expect(readPostDetail(DETAIL)?.authorName).toBe('Robin Baker');
    expect(readPostDetail({ ...DETAIL, authorName: null })).toMatchObject({
      authorId: DETAIL.authorId,
      authorName: null,
    });
    expect(readPostDetail({ ...DETAIL, authorId: null, authorName: null })).toMatchObject({
      authorId: null,
      authorName: null,
    });
  });

  it.each([
    ['a status there is none of', { status: 'live' }],
    ['a body that is not a document', { body: { version: 2, doc: { type: 'doc' } } }],
    ['a body with no document', { body: { version: 1 } }],
    ['a time that is not one', { updatedAt: 'yesterday' }],
    ['a category with no name', { categories: [{ id: 'c1', slug: 'x' }] }],
    [
      'an outcome there is none of',
      { revision: { id: 'r', number: 1, at: DETAIL.createdAt, outcome: 'merged' } },
    ],
    [
      'a revision id as the typed object it used to be',
      { revision: { ...DETAIL.revision, id: { value: DETAIL.revision.id } } },
    ],
    ['an excerpt that is not words', { excerpt: 7 }],
    ['an updated-on date that is not one', { updatedOn: 'last week' }],
    ['an author name that is not words', { authorName: { first: 'Robin' } }],
    // PP6.1b: an image is an id and words, or none - and one left out is no answer, since a save would clear it.
    ['an image with no words', { featuredImage: { mediaId: 'm' } }],
    ['an image with no id', { pinnableImage: { alt: 'Pin it' } }],
    ['an image that is only an id', { featuredImage: 'm' }],
    ['an answer that leaves an image out', { pinnableImage: undefined }],
  ])('refuses %s', (_, change) => {
    expect(readPostDetail({ ...DETAIL, ...change })).toBeNull();
  });

  it('reads a page of summaries and of words', () => {
    const summary = { ...DETAIL } as Record<string, unknown>;
    for (const field of [
      'body',
      'seoTitle',
      'metaDescription',
      'canonicalUrl',
      'categories',
      'tags',
      'revision',
    ]) {
      delete summary[field];
    }

    expect(readPostSummaryPage({ items: [summary], nextCursor: 'n' })?.items[0].title).toBe(
      'Apple pie',
    );
    expect(readPostSummaryPage({ items: [{ ...summary, id: 3 }], nextCursor: null })).toBeNull();
    // PP5.19: a summary names its author as a detail does.
    expect(readPostSummaryPage({ items: [summary], nextCursor: null })?.items[0].authorName).toBe(
      'Robin Baker',
    );
    expect(
      readPostSummaryPage({ items: [{ ...summary, authorName: 4 }], nextCursor: null }),
    ).toBeNull();
    // PP5.15: a summary reads its "Updated on" date as a detail does, and refuses one that is not a date.
    expect(
      readPostSummaryPage({
        items: [{ ...summary, updatedOn: '2026-11-28T09:00:00Z' }],
        nextCursor: null,
      })?.items[0].updatedOn,
    ).toBe('2026-11-28T09:00:00Z');
    expect(
      readPostSummaryPage({ items: [{ ...summary, updatedOn: 'soon' }], nextCursor: null }),
    ).toBeNull();
    expect(
      readPostTermPage({
        items: [{ id: 't', version: 'v', kind: 'shelf', name: 'x', slug: 'x', description: null }],
        nextCursor: null,
      }),
    ).toBeNull();
  });
});

const VERSION_ID = '9b8c7d6e-0000-4000-8000-000000000001';

const PAGE = {
  items: [{ id: VERSION_ID, number: 3, kind: 'draft', at: '2026-11-26T12:30:00Z' }],
  nextCursor: 'n',
};

const COMPARISON = {
  from: { revision: VERSION_ID, number: 3, at: '2026-11-26T12:30:00Z' },
  to: { revision: null, number: null, at: '2026-11-26T12:40:00.1234567+00:00' },
  fields: [{ field: 'seo-title', from: null, to: 'Pie', changed: true }],
  blocks: [
    { kind: 'unchanged', block: { type: 'paragraph' }, fromIndex: 0, toIndex: 0 },
    {
      kind: 'removed',
      block: { type: 'heading', attrs: { level: 2 }, content: [{ type: 'text', text: 'Old' }] },
      fromIndex: 1,
      toIndex: null,
    },
    { kind: 'added', block: { type: 'horizontalRule' }, fromIndex: null, toIndex: 1 },
  ],
};

describe('reading the people a post may be by (PP5.19)', () => {
  it('reads a page field by field, and nothing that is not one', () => {
    expect(
      readPostAuthorPage({
        items: [
          { id: 'a1', name: 'Robin Baker' },
          { id: 'a2', name: null },
        ],
        nextCursor: 'next',
      }),
    ).toEqual({
      items: [
        { id: 'a1', name: 'Robin Baker' },
        { id: 'a2', name: null },
      ],
      nextCursor: 'next',
    });
    // A name left out is no name, as the API's own null is.
    expect(
      readPostAuthorPage({ items: [{ id: 'a1' }], nextCursor: null })?.items[0].name,
    ).toBeNull();

    expect(readPostAuthorPage({ nextCursor: null })).toBeNull();
    expect(readPostAuthorPage({ items: {}, nextCursor: null })).toBeNull();
    expect(readPostAuthorPage({ items: [], nextCursor: 7 })).toBeNull();
    expect(readPostAuthorPage({ items: [{ id: 7, name: null }], nextCursor: null })).toBeNull();
    expect(readPostAuthorPage({ items: [{ id: 'a1', name: 7 }], nextCursor: null })).toBeNull();
    // The editor spells nobody as an empty id, so an empty one is not a person.
    expect(readPostAuthorPage({ items: [{ id: '', name: null }], nextCursor: null })).toBeNull();
    expect(readPostAuthorPage(null)).toBeNull();
  });

  it('takes a missing cursor as the last page', () => {
    expect(readPostAuthorPage({ items: [] })).toEqual({ items: [], nextCursor: null });
  });
});

describe('PostsClient history (PP5.12)', () => {
  let api: FakeApi;
  let client: PostsClient;

  beforeEach(() => {
    api = new FakeApi();
    TestBed.configureTestingModule({ providers: [{ provide: ApiClient, useValue: api }] });
    client = TestBed.inject(PostsClient);
  });

  it('reads a page of history, sending a cursor only when there is one', async () => {
    api.answer = { ok: true, status: 200, value: PAGE };
    const first = await client.history('apple-pie', DETAIL.id);
    await client.history('apple-pie', DETAIL.id, 'n');

    expect(first).toEqual({ ok: true, status: 200, value: PAGE });
    expect(api.calls.map((call) => [call.method, call.path, call.options])).toEqual([
      ['GET', `sites/apple-pie/posts/${DETAIL.id}/revisions`, { query: {} }],
      ['GET', `sites/apple-pie/posts/${DETAIL.id}/revisions`, { query: { cursor: 'n' } }],
    ]);
  });

  it('compares with the post as it stands by leaving a side out', async () => {
    api.answer = { ok: true, status: 200, value: COMPARISON };
    const compared = await client.compare('apple-pie', DETAIL.id, VERSION_ID, null);

    expect(compared.ok).toBe(true);
    expect(api.calls[0]).toEqual({
      method: 'GET',
      path: `sites/apple-pie/posts/${DETAIL.id}/revisions/compare`,
      options: { query: { from: VERSION_ID } },
    });
  });

  // PP5.21: a put-back settles one address - its own, one sent, or one asked for - and answers with the post.
  it('puts a post back at its own address, at one sent, or at a new one', async () => {
    api.answer = { ok: true, status: 200, value: DETAIL };

    const back = await client.restore('apple-pie', DETAIL.id, 'k1');
    await client.restore('apple-pie', DETAIL.id, 'k2', { slug: 'apple-pie-2' });
    await client.restore('apple-pie', DETAIL.id, 'k3', { derive: true });
    // "new" is an address a post may hold, so it can only ever mean an address here.
    await client.restore('apple-pie', DETAIL.id, 'k4', { slug: 'new' });

    expect(back.ok && back.value.slug).toBe('apple-pie');
    expect(api.calls.map((call) => [call.method, call.path, call.options])).toEqual([
      ['POST', `sites/apple-pie/posts/${DETAIL.id}/restore`, { idempotencyKey: 'k1' }],
      [
        'POST',
        `sites/apple-pie/posts/${DETAIL.id}/restore`,
        { body: { slug: 'apple-pie-2' }, idempotencyKey: 'k2' },
      ],
      [
        'POST',
        `sites/apple-pie/posts/${DETAIL.id}/restore`,
        { body: { deriveSlug: true }, idempotencyKey: 'k3' },
      ],
      [
        'POST',
        `sites/apple-pie/posts/${DETAIL.id}/restore`,
        { body: { slug: 'new' }, idempotencyKey: 'k4' },
      ],
    ]);
  });

  it('puts a version back with the version it read and its key', async () => {
    api.answer = {
      ok: true,
      status: 200,
      value: {
        current: DETAIL,
        changed: true,
        revision: VERSION_ID,
        number: 5,
        at: DETAIL.createdAt,
        kept: 'k-id',
      },
    };
    const restored = await client.restoreRevision('apple-pie', DETAIL.id, VERSION_ID, 'AAAA', 'k9');

    expect(restored.ok && restored.value.kept).toBe('k-id');
    expect(restored.ok && restored.value.current.title).toBe('Apple pie');
    expect(api.calls[0]).toEqual({
      method: 'POST',
      path: `sites/apple-pie/posts/${DETAIL.id}/revisions/${VERSION_ID}/restore`,
      options: { body: { version: 'AAAA' }, idempotencyKey: 'k9' },
    });
  });
});

describe('reading history', () => {
  it('reads a comparison field by field and block by block', () => {
    expect(readPostRevisionComparison(COMPARISON)).toEqual(COMPARISON);
    expect(readPostRevisionPage(PAGE)).toEqual(PAGE);
  });

  it.each([
    [
      'a field there is none of',
      { fields: [{ field: 'author', from: null, to: null, changed: true }] },
    ],
    ['a block change there is none of', { blocks: [{ ...COMPARISON.blocks[0], kind: 'moved' }] }],
    [
      'a block that is not a top-level block',
      { blocks: [{ ...COMPARISON.blocks[0], block: { type: 'listItem' } }] },
    ],
    ['a side that is half a version', { to: { revision: null, number: 3, at: COMPARISON.to.at } }],
    ['a side with no time', { from: { revision: VERSION_ID, number: 3 } }],
    [
      'an index that is not a whole number',
      { blocks: [{ ...COMPARISON.blocks[0], toIndex: 0.5 }] },
    ],
  ])('refuses %s', (_, change) => {
    expect(readPostRevisionComparison({ ...COMPARISON, ...change })).toBeNull();
  });

  it('refuses a version whose kind or id it does not know', () => {
    expect(
      readPostRevisionPage({ ...PAGE, items: [{ ...PAGE.items[0], kind: 'autosave' }] }),
    ).toBeNull();
    expect(
      readPostRevisionPage({ ...PAGE, items: [{ ...PAGE.items[0], id: { value: VERSION_ID } }] }),
    ).toBeNull();
  });

  it('reads a restore only with the post it left', () => {
    const answer = {
      current: DETAIL,
      changed: false,
      revision: VERSION_ID,
      number: 3,
      at: DETAIL.createdAt,
      kept: null,
    };
    expect(readPostRevisionRestored(answer)?.kept).toBeNull();
    expect(
      readPostRevisionRestored({ ...answer, current: { ...DETAIL, status: 'live' } }),
    ).toBeNull();
    expect(readPostRevisionRestored({ ...answer, post: DETAIL, current: undefined })).toBeNull();
  });
});

describe('PostsClient publishing (PP5.18)', () => {
  let api: FakeApi;
  let client: PostsClient;
  const post = `sites/apple-pie/posts/${DETAIL.id}`;

  beforeEach(() => {
    api = new FakeApi();
    TestBed.configureTestingModule({ providers: [{ provide: ApiClient, useValue: api }] });
    client = TestBed.inject(PostsClient);
  });

  it('asks a reviewer queue by its review state alone', async () => {
    api.answer = { ok: true, status: 200, value: { items: [], nextCursor: null } };
    await client.list('apple-pie', { review: 'submitted' });

    expect(api.calls[0].options).toEqual({ query: { review: 'submitted' } });
  });

  it('reads readiness, and sends every action with the version it read and its key', async () => {
    api.answer = {
      ok: true,
      status: 200,
      value: { postId: DETAIL.id, version: 'v', ready: true, items: [] },
    };
    await client.readiness('apple-pie', DETAIL.id);
    api.answer = { ok: true, status: 200, value: { current: DETAIL, changed: true } };
    await client.act('apple-pie', DETAIL.id, 'unpublish', 'v1', 'k1');
    await client.act('apple-pie', DETAIL.id, 'unschedule', 'v1', 'k2');
    await client.act('apple-pie', DETAIL.id, 'submit', 'v1', 'k3');
    await client.sendBack('apple-pie', DETAIL.id, 'v1', 'Add a photo.\nThanks', 'k4');
    api.answer = { ok: true, status: 200, value: PUBLISHED };
    await client.publish('apple-pie', DETAIL.id, 'v1', 'k5');
    await client.publish('apple-pie', DETAIL.id, 'v1', 'k6', 'approve');
    api.answer = { ok: true, status: 200, value: SCHEDULED };
    await client.schedule('apple-pie', DETAIL.id, 'v1', '2027-03-14', '02:30', 'k7');

    expect(api.calls.map((call) => [call.method, call.path, call.options])).toEqual([
      ['GET', `${post}/readiness`, {}],
      ['POST', `${post}/unpublish`, { body: { version: 'v1' }, idempotencyKey: 'k1' }],
      ['POST', `${post}/unschedule`, { body: { version: 'v1' }, idempotencyKey: 'k2' }],
      ['POST', `${post}/submit`, { body: { version: 'v1' }, idempotencyKey: 'k3' }],
      [
        'POST',
        `${post}/return`,
        { body: { version: 'v1', note: 'Add a photo.\nThanks' }, idempotencyKey: 'k4' },
      ],
      ['POST', `${post}/publish`, { body: { version: 'v1' }, idempotencyKey: 'k5' }],
      ['POST', `${post}/approve`, { body: { version: 'v1' }, idempotencyKey: 'k6' }],
      [
        'POST',
        `${post}/schedule`,
        { body: { version: 'v1', date: '2027-03-14', time: '02:30' }, idempotencyKey: 'k7' },
      ],
    ]);
  });

  it('passes a refusal through as it came', async () => {
    const problem = { status: 409, code: 'post-not-ready', title: 'Not ready.' };
    api.answer = { ok: false, problem };

    expect(await client.publish('apple-pie', DETAIL.id, 'v1', 'k')).toEqual({ ok: false, problem });
  });
});

const PUBLISHED = {
  current: { ...DETAIL, status: 'publishing' },
  changed: true,
  revision: '9b8c7d6e-0000-4000-8000-000000000009',
  number: 4,
  at: '2026-11-30T12:00:00Z',
};

const SCHEDULED = {
  current: { ...DETAIL, status: 'scheduled', scheduledAt: '2027-03-14T08:30:00Z' },
  changed: true,
  scheduledAt: '2027-03-14T08:30:00Z',
  timeZone: 'America/Chicago',
  localDate: '2027-03-14',
  localTime: '03:30',
};

const ITEM = {
  code: 'image-alt-missing',
  severity: 'warning',
  message: 'A photo has no description.',
  path: 'body.doc.content[2].attrs.alt',
  recipeId: null,
  recipeIssue: null,
};

describe('reading publishing answers (PP5.18)', () => {
  it('reads a review state, its note, and when it changed, and refuses one it does not know', () => {
    const returned = {
      ...DETAIL,
      review: 'returned',
      reviewNote: 'Add a photo.\nThanks',
      reviewChangedAt: '2026-11-30T12:00:00Z',
    };
    expect(readPostDetail(returned)).toMatchObject({
      review: 'returned',
      reviewNote: 'Add a photo.\nThanks',
      reviewChangedAt: '2026-11-30T12:00:00Z',
    });
    expect(readPostDetail({ ...DETAIL, review: 'approved' })).toBeNull();
    expect(readPostDetail({ ...DETAIL, review: undefined })).toBeNull();
    expect(readPostDetail({ ...DETAIL, reviewChangedAt: 'yesterday' })).toBeNull();
    expect(readPostDetail({ ...DETAIL, reviewNote: 3 })).toBeNull();
  });

  it('reads a post with no featured image by its code (PP6.1b)', () => {
    const readiness = readPostReadiness({
      postId: DETAIL.id,
      version: 'v',
      ready: true,
      items: [
        { ...ITEM, code: 'featured-image-missing', severity: 'warning', path: 'featuredImage' },
      ],
    });

    expect(readiness?.items[0]).toMatchObject({
      code: 'featured-image-missing',
      path: 'featuredImage',
    });
  });

  it('reads a photo the blog cannot use by its code (PP6.1a)', () => {
    const readiness = readPostReadiness({
      postId: DETAIL.id,
      version: 'v',
      ready: false,
      items: [{ ...ITEM, code: 'photo-unavailable', severity: 'blocking' }],
    });

    expect(readiness?.items[0]?.code).toBe('photo-unavailable');
  });

  it('keeps an item with a code it does not know, by its message and severity', () => {
    const readiness = readPostReadiness({
      postId: DETAIL.id,
      version: 'v',
      ready: false,
      items: [
        ITEM,
        {
          ...ITEM,
          code: 'video-missing',
          severity: 'blocking',
          path: null,
          message: 'Add a photo.',
        },
      ],
    });

    expect(readiness?.items).toEqual([
      ITEM,
      {
        code: null,
        severity: 'blocking',
        message: 'Add a photo.',
        path: null,
        recipeId: null,
        recipeIssue: null,
      },
    ]);
  });

  it('refuses an item whose severity or message it cannot read', () => {
    const page = (item: object) =>
      readPostReadiness({ postId: DETAIL.id, version: 'v', ready: true, items: [item] });
    expect(page({ ...ITEM, severity: 'info' })).toBeNull();
    expect(page({ ...ITEM, message: null })).toBeNull();
    expect(page({ ...ITEM, path: 3 })).toBeNull();
    expect(readPostReadiness({ postId: DETAIL.id, version: 'v', items: [] })).toBeNull();
  });

  it('reads a publish, a schedule, and a change only with the post they left', () => {
    expect(readPostPublished(PUBLISHED)?.current.status).toBe('publishing');
    expect(readPostPublished({ ...PUBLISHED, number: 1.5 })).toBeNull();
    expect(readPostPublished({ ...PUBLISHED, current: undefined })).toBeNull();
    expect(readPostScheduled(SCHEDULED)).toMatchObject({
      localTime: '03:30',
      timeZone: 'America/Chicago',
    });
    expect(readPostScheduled({ ...SCHEDULED, localTime: '3:30' })).toBeNull();
    expect(readPostScheduled({ ...SCHEDULED, localDate: '14/03/2027' })).toBeNull();
    expect(readPostChanged({ current: DETAIL, changed: false })?.changed).toBe(false);
    expect(readPostChanged({ current: DETAIL })).toBeNull();
  });
});
