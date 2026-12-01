import type { PostAuthor } from '../../core/posts/posts-client';
import { bylinePicker, bylineWords, NAMELESS } from './byline';
import { ACCOUNT, postDetail } from './post-fixtures.spec-helper';

const SAM = '3c2d1e0f-9a8b-4c7d-8e6f-5a4b3c2d1e0f';
const AMARA = '2b3c4d5e-6f7a-4b8c-9d0e-1f2a3b4c5d6e';
const NOBODY_NAMED = '1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d';

/** As the route gives them (PP5.19): no order at all. */
const WRITERS: readonly PostAuthor[] = [
  { id: NOBODY_NAMED, name: null },
  { id: SAM, name: 'Sam Crumb' },
  { id: ACCOUNT, name: 'Robin Baker' },
  { id: AMARA, name: 'Amara Okafor' },
];

const labels = (picker: { options: readonly { label: string }[] }) =>
  picker.options.map((option) => option.label);

describe('the byline picker (PP5.20)', () => {
  it('puts the caller first, then the others by name, with the nameless after them', () => {
    const picker = bylinePicker({
      writers: WRITERS,
      known: true,
      me: ACCOUNT,
      authorId: ACCOUNT,
      authorName: 'Robin Baker',
    });

    expect(labels(picker)).toEqual(['Robin Baker (you)', 'Amara Okafor', 'Sam Crumb', NAMELESS]);
    expect(picker.options[0].value).toBe(ACCOUNT);
    expect(picker.keptAuthor).toBe(false);
  });

  it('offers no one yet only while the post has no writer', () => {
    const none = bylinePicker({
      writers: WRITERS,
      known: true,
      me: ACCOUNT,
      authorId: '',
      authorName: null,
    });
    expect(labels(none)[0]).toBe('No one yet');
    expect(none.options[0].value).toBe('');

    const settled = bylinePicker({
      writers: WRITERS,
      known: true,
      me: ACCOUNT,
      authorId: SAM,
      authorName: 'Sam Crumb',
    });
    expect(labels(settled)).not.toContain('No one yet');
  });

  it('calls the caller You while their own name is not known', () => {
    // The list could not be read, or they have set no name: either way nothing here invents one.
    expect(
      labels(
        bylinePicker({ writers: [], known: false, me: ACCOUNT, authorId: '', authorName: null }),
      ),
    ).toEqual(['No one yet', 'You']);
    expect(
      labels(
        bylinePicker({
          writers: [{ id: ACCOUNT, name: null }],
          known: true,
          me: ACCOUNT,
          authorId: ACCOUNT,
          authorName: null,
        }),
      ),
    ).toEqual(['You']);
  });

  it("keeps a writer the blog no longer offers, by the post's own name for them", () => {
    const gone = bylinePicker({
      writers: WRITERS,
      known: true,
      me: ACCOUNT,
      authorId: 'c0ffee00-0000-4000-8000-000000000000',
      authorName: 'Dana Fields',
    });

    // Last, so the people who write here come first - and selected, so no save hands their post away.
    expect(labels(gone).at(-1)).toBe('Dana Fields');
    expect(gone.options.at(-1)?.value).toBe('c0ffee00-0000-4000-8000-000000000000');
    expect(gone.keptAuthor).toBe(true);

    const nameless = bylinePicker({
      writers: WRITERS,
      known: true,
      me: ACCOUNT,
      authorId: 'c0ffee00-0000-4000-8000-000000000000',
      authorName: null,
    });
    expect(labels(nameless).at(-1)).toBe(NAMELESS);
  });

  it("says nothing about a writer having left while the blog's people are not known", () => {
    const unread = bylinePicker({
      writers: [],
      known: false,
      me: ACCOUNT,
      authorId: SAM,
      authorName: 'Sam Crumb',
    });

    // Their option is kept either way, so the box shows its own value and no save moves the byline...
    expect(labels(unread)).toEqual(['You', 'Sam Crumb']);
    // ...but a list that could not be read knows nothing about who writes here, so it claims nothing.
    expect(unread.keptAuthor).toBe(false);
  });

  it('offers the caller once, whatever the post is by', () => {
    const picker = bylinePicker({
      writers: WRITERS,
      known: true,
      me: ACCOUNT,
      authorId: SAM,
      authorName: 'Sam Crumb',
    });

    expect(labels(picker).filter((label) => label.endsWith('(you)'))).toEqual([
      'Robin Baker (you)',
    ]);
    expect(picker.options.filter((option) => option.value === ACCOUNT)).toHaveLength(1);
  });

  it('names nobody when nobody is signed in, which only a session ending does', () => {
    expect(
      labels(
        bylinePicker({ writers: WRITERS, known: true, me: null, authorId: '', authorName: null }),
      ),
    ).toEqual(['No one yet', 'Amara Okafor', 'Robin Baker', 'Sam Crumb', NAMELESS]);
  });
});

describe("the byline in a sentence, which is an Author's (PP5.20)", () => {
  it('reads as theirs for their own post, and for one not made yet', () => {
    expect(bylineWords(postDetail({ authorId: ACCOUNT }), ACCOUNT)).toBe('Written by you.');
    expect(bylineWords(null, ACCOUNT)).toBe('Written by you.');
  });

  it('names somebody else by their name, and says when there is none', () => {
    expect(bylineWords(postDetail({ authorId: SAM, authorName: 'Sam Crumb' }), ACCOUNT)).toBe(
      'Written by Sam Crumb.',
    );
    // Somebody who has set no name is never named by an address (PP5.19).
    expect(bylineWords(postDetail({ authorId: SAM, authorName: null }), ACCOUNT)).toBe(
      'Written by another member of this blog.',
    );
    expect(bylineWords(postDetail({ authorId: null, authorName: null }), ACCOUNT)).toBe(
      'No one is named as its writer yet.',
    );
  });
});
