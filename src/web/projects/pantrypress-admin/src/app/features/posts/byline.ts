import type { PostAuthor, PostDetail } from '../../core/posts/posts-client';

/**
 * Who a post is by, as the editor offers it (PP5.20, POST-004): the picker's names for an Owner or Editor, and the
 * sentence an Author reads. Kept out of the screen so each decision is tested on its own. No rule here is the server's:
 * it decides who a byline may name (PP5.6), and this only chooses what to offer and how to say it.
 */

/** One name in the picker: the id a save sends (`''` for nobody), and what the person reads. */
export interface WriterOption {
  readonly value: string;
  readonly label: string;
}

export interface BylinePicker {
  readonly options: readonly WriterOption[];
  /**
   * True when the blog's people are known and the post is by none of them - suspended, or gone (PP5.19). Their option
   * is kept whether the list is known or not, so no save hands their post to somebody else; this says only whether we
   * know that the blog no longer offers them, because a list that could not be read knows nothing about anybody.
   */
  readonly keptAuthor: boolean;
}

/** What someone with no name of their own is called, until they set one at Your name (PP5.19b). */
export const NAMELESS = 'Someone with no name yet';

/**
 * Who chooses a byline, said to an Author, who does not (SITE-010). One sentence, in the editor beside the byline it
 * explains and in the publish panel beside the readiness item they cannot act on, because it is the same answer.
 */
export const WHO_CHOOSES = "An editor or this blog's owner chooses who a post is by.";

/**
 * The names to offer for a post's byline:
 *
 * - "No one yet" only while the post has no writer, so choosing one is a step forward and never a step back;
 * - the caller first, as themself, since giving a post to yourself is the common press;
 * - then everyone else the blog offers, by name, with the people who have set none after them;
 * - and last, when the post is already by somebody not offered, that person, by the name the post carries.
 *
 * The caller is offered even when their name could not be read, so a post can always be taken on. `known` is whether
 * the blog's people were read at all: without it, every writer but the caller would look like somebody who has left.
 */
export function bylinePicker(input: {
  readonly writers: readonly PostAuthor[];
  readonly known: boolean;
  readonly me: string | null;
  readonly authorId: string;
  readonly authorName: string | null;
}): BylinePicker {
  const { writers, known, me, authorId, authorName } = input;
  const options: WriterOption[] = [];
  if (authorId === '') {
    options.push({ value: '', label: 'No one yet' });
  }
  if (me !== null) {
    const name = writers.find((writer) => writer.id === me)?.name ?? null;
    options.push({ value: me, label: name === null ? 'You' : `${name} (you)` });
  }
  const others = writers.filter((writer) => writer.id !== me);
  const named = others.filter((writer) => writer.name !== null);
  const nameless = others.filter((writer) => writer.name === null);
  // By name for the reader; the people with no name by id, so the order is the same on every screen and every load.
  named.sort(
    (left, right) =>
      (left.name ?? '').localeCompare(right.name ?? '') || left.id.localeCompare(right.id),
  );
  nameless.sort((left, right) => left.id.localeCompare(right.id));
  for (const writer of [...named, ...nameless]) {
    options.push({ value: writer.id, label: writer.name ?? NAMELESS });
  }
  // The writer the post has is always offered, known list or not: a box that cannot show its own value is no box.
  const offered = authorId === '' || options.some((option) => option.value === authorId);
  if (!offered) {
    options.push({ value: authorId, label: authorName ?? NAMELESS });
  }
  return { options, keptAuthor: known && !offered };
}

/**
 * The byline in a sentence, which is all an Author is shown (PP5.20's restriction): their own posts are theirs, and
 * who a post is by is an Editor's or the Owner's to choose. A post not made yet is the caller's, so it reads as theirs.
 */
export function bylineWords(post: PostDetail | null, me: string | null): string {
  if (post === null || (me !== null && post.authorId === me)) {
    return 'Written by you.';
  }
  if (post.authorId === null) {
    return 'No one is named as its writer yet.';
  }
  return post.authorName === null
    ? 'Written by another member of this blog.'
    : `Written by ${post.authorName}.`;
}
