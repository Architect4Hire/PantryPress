import { PostDrafts } from '../../core/posts/post-drafts';
import { TestBed } from '@angular/core/testing';
import {
  changedFields,
  contentOf,
  EMPTY_FIELDS,
  fieldsFrom,
  placeErrors,
  restoreFields,
  withFields,
} from './post-form';
import { body, postDetail } from './post-fixtures.spec-helper';

describe('the post form (PP5.11)', () => {
  it('sends a new post with no address unless one was typed, and blank boxes as none', () => {
    const content = contentOf({ ...EMPTY_FIELDS, title: 'Pie', seoTitle: '   ' }, null);

    expect(content).toEqual({
      title: 'Pie',
      slug: null,
      excerpt: null,
      body: EMPTY_FIELDS.body,
      authorId: null,
      seoTitle: null,
      metaDescription: null,
      canonicalUrl: null,
      categoryIds: [],
      tagIds: [],
    });
  });

  it('sends a saved post back as it was read, byline and address included', () => {
    const post = postDetail({
      authorId: 'someone-else',
      categories: [{ id: 'c1', name: 'Pies', slug: 'pies' }],
    });
    const fields = { ...fieldsFrom(post), excerpt: 'Flaky.' };

    expect(contentOf(fields, post)).toEqual(
      expect.objectContaining({
        slug: 'apple-pie',
        authorId: 'someone-else',
        excerpt: 'Flaky.',
        categoryIds: ['c1'],
        body: post.body,
      }),
    );
    // The name is the writer's account's to set, so a save never carries one (PP5.19).
    expect(contentOf(fields, post)).not.toHaveProperty('authorName');
  });

  it('sends no address for a blank box on a saved post, and trims an address and a link', () => {
    const post = postDetail();
    const fields = { ...fieldsFrom(post), slug: '  ', canonicalUrl: ' https://old.example/pie ' };

    expect(contentOf(fields, post)).toEqual(
      expect.objectContaining({ slug: null, canonicalUrl: 'https://old.example/pie' }),
    );
    expect(contentOf({ ...fields, slug: ' pie ' }, post).slug).toBe('pie');
  });

  it('keeps words as typed, white space and all', () => {
    expect(contentOf({ ...EMPTY_FIELDS, title: '  Pie ' }, null).title).toBe('  Pie ');
  });

  it('tells which fields differ, the body by value', () => {
    const post = postDetail();
    const same = { ...fieldsFrom(post), body: JSON.parse(JSON.stringify(post.body)) };

    expect(changedFields(fieldsFrom(post), same)).toEqual([]);
    expect(
      changedFields(fieldsFrom(post), { ...same, body: body('Other'), tagIds: ['t'] }),
    ).toEqual(['body', 'tagIds']);
  });

  it('keeps only the edited fields over a newer copy', () => {
    const latest = { ...EMPTY_FIELDS, title: 'Newer', excerpt: 'Theirs' };
    const mine = { ...EMPTY_FIELDS, title: 'Mine', excerpt: 'Mine too' };

    expect(withFields(latest, mine, ['excerpt'])).toEqual({ ...latest, excerpt: 'Mine too' });
  });

  it('places errors on their boxes, a body error under the editor, the rest apart', () => {
    expect(
      placeErrors({
        title: ['Give the post a title.'],
        'content.slug': ['That address is taken.'],
        'body.doc.content[2].attrs.href': ['Link to a web address.'],
        'categoryIds[1]': ['That category is gone.'],
        authorId: ['Not a member.'],
      }),
    ).toEqual({
      slots: {
        title: 'Give the post a title.',
        slug: 'That address is taken.',
        body: 'Link to a web address.',
        categoryIds: 'That category is gone.',
      },
      elsewhere: ['Not a member.'],
    });
  });

  it('reads back only a form that is one', () => {
    expect(restoreFields(EMPTY_FIELDS as unknown as Record<string, unknown>)).toEqual(EMPTY_FIELDS);
    expect(
      restoreFields({ ...EMPTY_FIELDS, title: 3 } as unknown as Record<string, unknown>),
    ).toBeNull();
    expect(
      restoreFields({ ...EMPTY_FIELDS, body: { doc: {} } } as unknown as Record<string, unknown>),
    ).toBeNull();
    expect(
      restoreFields({ ...EMPTY_FIELDS, tagIds: [1] } as unknown as Record<string, unknown>),
    ).toBeNull();
  });
});

describe('post drafts', () => {
  beforeEach(() => localStorage.clear());

  it('are filed by account, site, and post, and forgotten on signing out', () => {
    const drafts = TestBed.inject(PostDrafts);
    const draft = {
      postId: null,
      baseVersion: null,
      fields: { title: 'x' },
      edited: ['title'],
      outstanding: null,
    };
    drafts.write('a1', 'apple-pie', null, draft);

    expect(drafts.read('a1', 'apple-pie', null)).toEqual(draft);
    expect(drafts.read('a2', 'apple-pie', null)).toBeNull();
    expect(drafts.read('a1', 'plum-tart', null)).toBeNull();
    expect(localStorage.getItem('pp-post-draft:a1:apple-pie:new')).not.toBeNull();

    localStorage.setItem('pp-recipe-draft:a1:apple-pie:new', '{}');
    drafts.clearAll();
    expect(localStorage.getItem('pp-post-draft:a1:apple-pie:new')).toBeNull();
    expect(localStorage.getItem('pp-recipe-draft:a1:apple-pie:new')).toBe('{}');
    drafts.write('a1', 'apple-pie', null, draft);
    expect(localStorage.getItem('pp-post-draft:a1:apple-pie:new')).toBeNull();
  });

  it('read back nothing that is not a draft', () => {
    localStorage.setItem('pp-post-draft:a1:apple-pie:new', '{"postId":null}');
    localStorage.setItem(
      'pp-post-draft:a1:apple-pie:p1',
      JSON.stringify({
        postId: 'p1',
        baseVersion: 'v',
        fields: {},
        edited: [],
        outstanding: { key: '', version: null, content: {}, sentAt: '' },
      }),
    );

    expect(TestBed.inject(PostDrafts).read('a1', 'apple-pie', null)).toBeNull();
    expect(TestBed.inject(PostDrafts).read('a1', 'apple-pie', 'p1')).toBeNull();
  });
});
