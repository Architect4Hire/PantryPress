import { PostDrafts } from '../../core/posts/post-drafts';
import { TestBed } from '@angular/core/testing';
import {
  changedFields,
  contentOf,
  differsFrom,
  EMPTY_FIELDS,
  fieldsFrom,
  placeErrors,
  restoreFields,
  withFields,
} from './post-form';
import { body, postDetail } from './post-fixtures.spec-helper';

describe('the post form (PP5.11)', () => {
  it('sends a new post with no address unless one was typed, and blank boxes as none', () => {
    const content = contentOf({ ...EMPTY_FIELDS, title: 'Pie', seoTitle: '   ' });

    expect(content).toEqual({
      title: 'Pie',
      slug: null,
      excerpt: null,
      body: EMPTY_FIELDS.body,
      authorId: null,
      seoTitle: null,
      metaDescription: null,
      canonicalUrl: null,
      featuredImage: null,
      pinnableImage: null,
      categoryIds: [],
      tagIds: [],
    });
  });

  // PP6.1b: no box holds the images yet, so a save sends them back exactly as read; one left out would clear it.
  it('sends the featured and pinnable images back as they were read', () => {
    const featuredImage = { mediaId: 'm1', alt: ' A slice ' };
    const pinnableImage = { mediaId: 'm2', alt: '' };
    const post = postDetail({ featuredImage, pinnableImage });

    expect(contentOf({ ...fieldsFrom(post), title: 'Plum pie' })).toEqual(
      expect.objectContaining({ title: 'Plum pie', featuredImage, pinnableImage }),
    );
    expect(differsFrom(fieldsFrom(post), post)).toBe(false);
    expect(changedFields(fieldsFrom(post), { ...fieldsFrom(post), featuredImage: null })).toEqual([
      'featuredImage',
    ]);
  });

  it('sends a saved post back as it was read, byline and address included', () => {
    const post = postDetail({
      authorId: 'someone-else',
      categories: [{ id: 'c1', name: 'Pies', slug: 'pies' }],
    });
    const fields = { ...fieldsFrom(post), excerpt: 'Flaky.' };

    expect(contentOf(fields)).toEqual(
      expect.objectContaining({
        slug: 'apple-pie',
        authorId: 'someone-else',
        excerpt: 'Flaky.',
        categoryIds: ['c1'],
        body: post.body,
      }),
    );
    // The name is the writer's account's to set, so a save never carries one (PP5.19).
    expect(contentOf(fields)).not.toHaveProperty('authorName');
  });

  it('sends the byline the picker holds, and nobody as none (PP5.20)', () => {
    const post = postDetail({ authorId: 'someone-else' });

    expect(contentOf({ ...fieldsFrom(post), authorId: 'chosen-one' }).authorId).toBe('chosen-one');
    expect(contentOf({ ...fieldsFrom(post), authorId: '' }).authorId).toBeNull();
    // A post with no writer reads back as none, so the form and the post agree and nothing is saved over it.
    expect(fieldsFrom(postDetail({ authorId: null })).authorId).toBe('');
  });

  it('counts a byline as a change of its own, so choosing a writer is saved', () => {
    const post = postDetail({ authorId: 'someone-else' });

    expect(differsFrom(fieldsFrom(post), post)).toBe(false);
    expect(differsFrom({ ...fieldsFrom(post), authorId: 'chosen-one' }, post)).toBe(true);
    expect(changedFields(fieldsFrom(post), { ...fieldsFrom(post), authorId: '' })).toEqual([
      'authorId',
    ]);
  });

  it('sends no address for a blank box on a saved post, and trims an address and a link', () => {
    const post = postDetail();
    const fields = { ...fieldsFrom(post), slug: '  ', canonicalUrl: ' https://old.example/pie ' };

    expect(contentOf(fields)).toEqual(
      expect.objectContaining({ slug: null, canonicalUrl: 'https://old.example/pie' }),
    );
    expect(contentOf({ ...fields, slug: ' pie ' }).slug).toBe('pie');
  });

  it('keeps words as typed, white space and all', () => {
    expect(contentOf({ ...EMPTY_FIELDS, title: '  Pie ' }).title).toBe('  Pie ');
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
        'content.status': ['Not a status.'],
      }),
    ).toEqual({
      slots: {
        title: 'Give the post a title.',
        slug: 'That address is taken.',
        body: 'Link to a web address.',
        categoryIds: 'That category is gone.',
        // The byline has a box of its own now (PP5.20), so its refusal is shown beside the picker.
        authorId: 'Not a member.',
      },
      elsewhere: ['Not a status.'],
    });
  });

  // PP6.9: each image has a box of its own now, so a refusal of its photo or its words goes beside it.
  it('puts a refused image beside that image', () => {
    expect(
      placeErrors({
        'content.featuredImage.mediaId': ["This photo isn't one this blog can use."],
        'pinnableImage.alt': ['Keep the description on one line.'],
      }),
    ).toEqual({
      slots: {
        featuredImage: "This photo isn't one this blog can use.",
        pinnableImage: 'Keep the description on one line.',
      },
      elsewhere: [],
    });
  });

  // PP6.1b: a draft kept before the images existed takes the post's own, so its save never clears them; one that holds
  // them keeps them, none included; and one holding something that is not an image is no form.
  it('gives a draft kept before the images the images the post has, and refuses one that is not an image', () => {
    const images = {
      featuredImage: { mediaId: 'm1', alt: 'A slice' },
      pinnableImage: { mediaId: 'm2', alt: '' },
    };
    const kept: Record<string, unknown> = { ...EMPTY_FIELDS };
    delete kept['featuredImage'];
    delete kept['pinnableImage'];

    expect(restoreFields(kept, '', images)).toEqual({ ...EMPTY_FIELDS, ...images });
    expect(restoreFields(kept, '')).toEqual(EMPTY_FIELDS);
    expect(restoreFields({ ...kept, featuredImage: null }, '', images)?.featuredImage).toBeNull();
    expect(
      restoreFields({ ...kept, pinnableImage: { mediaId: 'm3', alt: 'Pin it' } }, '', images)
        ?.pinnableImage,
    ).toEqual({ mediaId: 'm3', alt: 'Pin it' });
    for (const broken of ['m1', { mediaId: 'm1' }, { alt: 'x' }, { mediaId: 1, alt: '' }]) {
      expect(restoreFields({ ...kept, featuredImage: broken }, '', images)).toBeNull();
    }
  });

  it('reads back only a form that is one', () => {
    expect(restoreFields(EMPTY_FIELDS as unknown as Record<string, unknown>, '')).toEqual(
      EMPTY_FIELDS,
    );
    expect(
      restoreFields({ ...EMPTY_FIELDS, title: 3 } as unknown as Record<string, unknown>, ''),
    ).toBeNull();
    expect(
      restoreFields(
        { ...EMPTY_FIELDS, body: { doc: {} } } as unknown as Record<string, unknown>,
        '',
      ),
    ).toBeNull();
    expect(
      restoreFields({ ...EMPTY_FIELDS, tagIds: [1] } as unknown as Record<string, unknown>, ''),
    ).toBeNull();
    expect(
      restoreFields({ ...EMPTY_FIELDS, authorId: 3 } as unknown as Record<string, unknown>, ''),
    ).toBeNull();
  });

  it('gives a draft kept before the byline was a field the writer the post has (PP5.20)', () => {
    // A draft as this app kept one before the byline was a field of its own.
    const kept: Record<string, unknown> = { ...EMPTY_FIELDS };
    delete kept['authorId'];

    // The post's own writer, so the next save sends them back rather than clearing the byline.
    expect(restoreFields(kept, 'someone-else')?.authorId).toBe('someone-else');
    expect(restoreFields(kept, '')?.authorId).toBe('');
    // A draft that holds one keeps it, whatever the post says.
    expect(restoreFields({ ...kept, authorId: 'chosen-one' }, 'someone-else')?.authorId).toBe(
      'chosen-one',
    );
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
