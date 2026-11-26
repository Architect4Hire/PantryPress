import {
  PastedIngredientLine,
  PastedIngredientList,
  PastedStepList,
} from '../../core/recipes/recipes-client';
import { ingredientFlag, STEP_PASTE_REASONS } from './recipe-parse-problems';
import { ChosenGroup, PART_LIMITS, PartKind } from './recipe-parts';

/**
 * A pasted list under review (RCP-003): what the server proposed, and what the person chose to add. Nothing is changed
 * here but the choices; every word added is the pasted line's, exactly.
 */

/** One part of what the server read from a line, in the line's own words ("Amount: 2 ½"). */
export interface ReadAs {
  readonly label: string;
  readonly text: string;
}

export interface ReviewItem {
  readonly key: string;
  /** The words that would be added: an ingredient line as pasted, or a step with its number cut off. */
  readonly text: string;
  /** What the review shows for it: its words, or the pasted line when there are none (`Step 4`). */
  readonly label: string;
  readonly include: boolean;
  /** Whether it can be added at all: a line that is only a step number has nothing to add. */
  readonly addable: boolean;
  /** Why the line is flagged, in plain words; null when it is not. */
  readonly flag: string | null;
  /** What was read from a parsed ingredient line; null for steps and unread lines. */
  readonly readAs: readonly ReadAs[] | null;
}

export interface ReviewGroup {
  readonly key: string;
  /** The heading the server proposed; null for parts before any heading. */
  readonly heading: string | null;
  /** The heading's line exactly as pasted, which becomes a part again when `asLine` is chosen. */
  readonly headingOriginalText: string | null;
  /** The person says the heading is really a line (or step). */
  readonly asLine: boolean;
  readonly items: readonly ReviewItem[];
}

export interface Review {
  readonly kind: PartKind;
  readonly groups: readonly ReviewGroup[];
}

/** What was read from a parsed line: each part cut from the line itself, so the words are the blogger's. */
export function readAsOf(line: PastedIngredientLine): ReadAs[] | null {
  if (line.status !== 'parsed') {
    return null;
  }
  const cut = (span: { start: number; length: number } | null) =>
    span === null ? null : line.originalText.slice(span.start, span.start + span.length);
  const amount = cut(line.quantitySpan) ?? (line.quantity?.kind === 'to-taste' ? 'to taste' : null);
  const parts: ReadAs[] = [];
  const add = (label: string, text: string | null) => {
    if (text !== null && text !== '') {
      parts.push({ label, text });
    }
  };
  add('Amount', amount);
  add('Unit', cut(line.unitSpan));
  add('Ingredient', line.item);
  add('Note', line.note);
  return parts;
}

export function ingredientReview(list: PastedIngredientList): Review {
  let n = 0;
  const key = () => `p${(n += 1)}`;
  return {
    kind: 'ingredients',
    groups: list.groups.map((group) => ({
      key: key(),
      heading: group.heading,
      headingOriginalText: group.headingOriginalText,
      asLine: false,
      items: group.lines.map((line) => ({
        key: key(),
        text: line.originalText,
        label: line.originalText,
        // An unread line is kept as written, like any other (RCP-002): it is flagged, never left out by itself.
        include: true,
        addable: true,
        flag: line.status === 'unparsed' ? ingredientFlag(line.problem) : null,
        readAs: readAsOf(line),
      })),
    })),
  };
}

export function stepReview(list: PastedStepList): Review {
  let n = 0;
  const key = () => `p${(n += 1)}`;
  return {
    kind: 'steps',
    groups: list.groups.map((group) => ({
      key: key(),
      heading: group.heading,
      headingOriginalText: group.headingOriginalText,
      asLine: false,
      items: group.steps.map((step) => {
        const addable = step.problem !== 'no-text';
        return {
          key: key(),
          text: step.text,
          label: step.text === '' ? step.originalText : step.text,
          include: addable,
          addable,
          flag: step.problem === null ? null : STEP_PASTE_REASONS[step.problem],
          readAs: null,
        };
      }),
    })),
  };
}

export function toggleItem(review: Review, key: string, include: boolean): Review {
  return {
    ...review,
    groups: review.groups.map((group) => ({
      ...group,
      items: group.items.map((item) =>
        item.key === key && item.addable ? { ...item, include } : item,
      ),
    })),
  };
}

export function toggleHeading(review: Review, key: string, asLine: boolean): Review {
  return {
    ...review,
    groups: review.groups.map((group) =>
      group.key === key && group.heading !== null ? { ...group, asLine } : group,
    ),
  };
}

/**
 * The groups to add, in order. A heading turned into a line opens its group with that line, in its pasted words, and the
 * group joins the one before it, since it has no heading of its own. Unchosen lines are left out, and so is a group with
 * none chosen: leaving out every line of a group leaves out the group.
 */
export function chosen(review: Review): ChosenGroup[] {
  const groups: { heading: string | null; items: string[] }[] = [];
  for (const group of review.groups) {
    const items = group.items.filter((item) => item.include).map((item) => item.text);
    if (group.heading !== null && !group.asLine) {
      if (items.length > 0) {
        groups.push({ heading: group.heading, items });
      }
      continue;
    }
    if (items.length === 0 && !group.asLine) {
      continue;
    }
    if (group.asLine && group.headingOriginalText !== null) {
      items.unshift(group.headingOriginalText);
    }
    const previous = groups.at(-1);
    if (previous !== undefined) {
      previous.items.push(...items);
    } else {
      groups.push({ heading: null, items });
    }
  }
  return groups;
}

/** How many lines (or steps) the review would add. */
export function chosenCount(review: Review): number {
  return chosen(review).reduce((sum, group) => sum + group.items.length, 0);
}

/**
 * Why the chosen parts cannot all be added to a recipe that already has `groups` groups and `items` parts, in plain
 * words; null when they fit. The server's limits (`RecipeLimits`), said before a save would be refused.
 */
export function overLimit(
  review: Review,
  existing: { readonly groups: number; readonly items: number },
): string | null {
  const limit = PART_LIMITS[review.kind];
  const picked = chosen(review);
  const items = existing.items + picked.reduce((sum, group) => sum + group.items.length, 0);
  // A first group with no heading joins the recipe's last group, so it adds no group of its own when there is one.
  const newGroups = picked.filter(
    (group, i) => !(i === 0 && group.heading === null && existing.groups > 0),
  ).length;
  const groups = existing.groups + newGroups;
  const noun = review.kind === 'ingredients' ? 'ingredient lines' : 'steps';
  if (items > limit.items) {
    return `A recipe holds up to ${limit.items} ${noun}. Adding these would make ${items}. Leave some out to add the rest.`;
  }
  if (groups > limit.groups) {
    return `A recipe holds up to ${limit.groups} groups of ${noun}. Adding these would make ${groups}. Turn some headings into lines, or leave out every line of a group.`;
  }
  return null;
}
