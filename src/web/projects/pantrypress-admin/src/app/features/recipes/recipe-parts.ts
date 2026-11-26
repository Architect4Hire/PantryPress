import { SavedGroupKeys, SaveKeys } from '../../core/recipes/recipe-drafts';
import { RecipeDetail } from '../../core/recipes/recipes-client';

/**
 * The recipe editor's ingredients and steps (PP4.14, RCP-002, RCP-003), as the person edits them: groups in order, each
 * with an optional heading and its lines (or steps) in order. Every part carries the screen's own `key`, which never
 * changes while it is on screen, and the `id` the server gave it, or null until a save answers with one. Ids are the
 * server's; keys never leave this device, except in the draft that keeps the screen's work.
 *
 * Everything here is pure: the screen asks for a change and gets the new groups back.
 */

export type PartKind = 'ingredients' | 'steps';

/** One ingredient line or one step: the blogger's words exactly as typed. */
export interface PartFields {
  readonly key: string;
  readonly id: string | null;
  readonly text: string;
}

export interface GroupFields {
  readonly key: string;
  readonly id: string | null;
  /** The heading as typed; empty for none. */
  readonly heading: string;
  readonly items: readonly PartFields[];
}

/**
 * How much one recipe holds (`RecipeLimits`, PP4.11). The server's numbers, shown so the person is told before a save is
 * refused; the server still decides.
 */
export const PART_LIMITS: Readonly<Record<PartKind, { groups: number; items: number }>> = {
  ingredients: { groups: 20, items: 200 },
  steps: { groups: 20, items: 100 },
};

/** The longest text a box takes (`RecipeLimits`): a line, a step, and a heading. */
export const PART_TEXT_LIMITS: Readonly<Record<PartKind | 'heading', number>> = {
  ingredients: 500,
  steps: 2000,
  heading: 100,
};

/** A key for a part made on this screen. A server id is a GUID, so the two never meet. */
export function newPartKey(): string {
  return `n-${crypto.randomUUID()}`;
}

/** Text the server would refuse as empty: nothing but white space and invisible format characters (`RecipeText`). */
export function isBlank(text: string): boolean {
  return /^[\s\p{Cf}]*$/u.test(text);
}

/** A recipe's ingredient groups as the screen shows them; a part's key is its id. */
export function ingredientGroupsFrom(recipe: RecipeDetail): GroupFields[] {
  return recipe.ingredientGroups.map((group) => ({
    key: group.id,
    id: group.id,
    heading: group.heading ?? '',
    items: group.lines.map((line) => ({ key: line.id, id: line.id, text: line.originalText })),
  }));
}

export function stepGroupsFrom(recipe: RecipeDetail): GroupFields[] {
  return recipe.stepGroups.map((group) => ({
    key: group.id,
    id: group.id,
    heading: group.heading ?? '',
    items: group.steps.map((step) => ({ key: step.id, id: step.id, text: step.text })),
  }));
}

/** A group as the API takes it, generically: the heading, and the parts' ids and words. */
export interface PartGroupInput {
  readonly id: string | null;
  readonly heading: string | null;
  readonly items: readonly { readonly id: string | null; readonly text: string }[];
}

/**
 * The groups to save, and which part went where. A blank line or step is left out: it has no words to keep, and the
 * server refuses blank text, so it stays on this screen (and in the draft) until something is typed in it. A blank heading
 * is no heading. Every other word is sent exactly as typed.
 */
export function readParts(groups: readonly GroupFields[]): {
  readonly inputs: PartGroupInput[];
  readonly keys: SavedGroupKeys[];
} {
  const inputs: PartGroupInput[] = [];
  const keys: SavedGroupKeys[] = [];
  for (const group of groups) {
    const items = group.items.filter((item) => !isBlank(item.text));
    inputs.push({
      id: group.id,
      heading: isBlank(group.heading) ? null : group.heading,
      items: items.map((item) => ({ id: item.id, text: item.text })),
    });
    keys.push({ group: group.key, items: items.map((item) => item.key) });
  }
  return { inputs, keys };
}

/** A group as the server answered it: its id and its parts' ids, in order. */
export interface AnsweredGroup {
  readonly id: string;
  readonly items: readonly { readonly id: string }[];
}

/**
 * The server's ids given to the parts a save sent new. The answer's parts are in the order the save sent them (PP4.11),
 * so slot `g`, `i` of the answer is the part whose key the save kept at that slot. An answer of another shape - one that
 * is not this save's - gives nothing; a part already holding an id keeps it.
 */
export function adoptIds(
  groups: readonly GroupFields[],
  sent: readonly SavedGroupKeys[],
  answer: readonly AnsweredGroup[],
): readonly GroupFields[] {
  if (
    sent.length !== answer.length ||
    sent.some((group, g) => group.items.length !== answer[g].items.length)
  ) {
    return groups;
  }
  const ids = new Map<string, string>();
  sent.forEach((group, g) => {
    ids.set(group.group, answer[g].id);
    group.items.forEach((key, i) => ids.set(key, answer[g].items[i].id));
  });
  let changed = false;
  const next = groups.map((group) => {
    const items = group.items.map((item) => {
      const id = item.id === null ? ids.get(item.key) : undefined;
      if (id === undefined) {
        return item;
      }
      changed = true;
      return { ...item, id };
    });
    const id = group.id === null ? ids.get(group.key) : undefined;
    if (id !== undefined) {
      changed = true;
    }
    return { ...group, id: id ?? group.id, items };
  });
  return changed ? next : groups;
}

/**
 * The ids of the parts a save left out let go: a blank part is never sent, and a part left out of a save is removed
 * (PP4.11), so a line emptied and typed in again must be saved as new, not named by a row the server no longer has.
 */
export function forgetUnsent(
  groups: readonly GroupFields[],
  sent: readonly SavedGroupKeys[],
): readonly GroupFields[] {
  const sentKeys = new Set(sent.flatMap((group) => [group.group, ...group.items]));
  let changed = false;
  const next = groups.map((group) => {
    const id = group.id !== null && !sentKeys.has(group.key) ? null : group.id;
    const items = group.items.map((item) => {
      if (item.id !== null && !sentKeys.has(item.key)) {
        changed = true;
        return { ...item, id: null };
      }
      return item;
    });
    if (id !== group.id) {
      changed = true;
    }
    return { ...group, id, items };
  });
  return changed ? next : groups;
}

/**
 * Each part's id as `known` (the autosave) holds it, by key: the autosave is where ids come from - a server answer - and
 * where they are let go, so a form that has not caught up can neither drop an id a save gave nor bring back one a save
 * removed. A key `known` does not have keeps what it came with.
 */
export function withKnownIds(
  groups: readonly GroupFields[],
  known: readonly GroupFields[],
): readonly GroupFields[] {
  const ids = new Map<string, string | null>();
  for (const group of known) {
    ids.set(group.key, group.id);
    for (const item of group.items) {
      ids.set(item.key, item.id);
    }
  }
  if (ids.size === 0) {
    return groups;
  }
  const idOf = (key: string, id: string | null) => (ids.has(key) ? (ids.get(key) ?? null) : id);
  return groups.map((group) => ({
    ...group,
    id: idOf(group.key, group.id),
    items: group.items.map((item) => ({ ...item, id: idOf(item.key, item.id) })),
  }));
}

/**
 * The parts with any id the recipe no longer has let go, so their words are saved as new parts. Used when the person
 * keeps their edits over a newer copy in which a part was removed: sent with its old id, the save would be refused.
 */
export function keepKnownIds(
  groups: readonly GroupFields[],
  recipe: readonly AnsweredGroup[],
): readonly GroupFields[] {
  const groupIds = new Set(recipe.map((group) => group.id));
  const itemIds = new Set(recipe.flatMap((group) => group.items.map((item) => item.id)));
  return groups.map((group) => ({
    ...group,
    id: group.id !== null && groupIds.has(group.id) ? group.id : null,
    items: group.items.map((item) => ({
      ...item,
      id: item.id !== null && itemIds.has(item.id) ? item.id : null,
    })),
  }));
}

/** Where a part is: its group's index and its own. */
export interface PartPlace {
  readonly group: number;
  readonly index: number;
}

export function findItem(groups: readonly GroupFields[], key: string): PartPlace | null {
  for (let g = 0; g < groups.length; g += 1) {
    const index = groups[g].items.findIndex((item) => item.key === key);
    if (index >= 0) {
      return { group: g, index };
    }
  }
  return null;
}

export type Direction = 'up' | 'down';

/**
 * Moves a line or step one place. Up from a group's first part puts it last in the group before; down from a group's
 * last part puts it first in the group after: so two keys reach every place, and no separate "move to group" is needed.
 * Null when there is nowhere to go.
 */
export function moveItem(
  groups: readonly GroupFields[],
  key: string,
  direction: Direction,
): { readonly groups: GroupFields[]; readonly to: PartPlace } | null {
  const from = findItem(groups, key);
  if (from === null) {
    return null;
  }
  const next = groups.map((group) => ({ ...group, items: [...group.items] }));
  const source = next[from.group].items;
  const [part] = source.splice(from.index, 1);
  let to: PartPlace;
  if (direction === 'up') {
    if (from.index > 0) {
      to = { group: from.group, index: from.index - 1 };
    } else if (from.group > 0) {
      to = { group: from.group - 1, index: next[from.group - 1].items.length };
    } else {
      return null;
    }
  } else if (from.index < groups[from.group].items.length - 1) {
    to = { group: from.group, index: from.index + 1 };
  } else if (from.group < groups.length - 1) {
    to = { group: from.group + 1, index: 0 };
  } else {
    return null;
  }
  next[to.group].items.splice(to.index, 0, part);
  return { groups: next, to };
}

/** Moves a whole group one place; null when it is already at that end. */
export function moveGroup(
  groups: readonly GroupFields[],
  key: string,
  direction: Direction,
): { readonly groups: GroupFields[]; readonly to: number } | null {
  const from = groups.findIndex((group) => group.key === key);
  const to = direction === 'up' ? from - 1 : from + 1;
  if (from < 0 || to < 0 || to >= groups.length) {
    return null;
  }
  const next = [...groups];
  const [group] = next.splice(from, 1);
  next.splice(to, 0, group);
  return { groups: next, to };
}

/** The groups without one part. */
export function removeItem(groups: readonly GroupFields[], key: string): GroupFields[] {
  return groups.map((group) => ({
    ...group,
    items: group.items.filter((item) => item.key !== key),
  }));
}

export function removeGroup(groups: readonly GroupFields[], key: string): GroupFields[] {
  return groups.filter((group) => group.key !== key);
}

/** A new, empty part at `index` of the group with `groupKey`; its key is answered for focus. */
export function insertItem(
  groups: readonly GroupFields[],
  groupKey: string,
  index: number,
): { readonly groups: GroupFields[]; readonly key: string } {
  const key = newPartKey();
  return {
    key,
    groups: groups.map((group) =>
      group.key === groupKey
        ? {
            ...group,
            items: [
              ...group.items.slice(0, index),
              { key, id: null, text: '' },
              ...group.items.slice(index),
            ],
          }
        : group,
    ),
  };
}

/** A new group at the end, with one empty part to type in; a first group has no heading to ask for. */
export function addGroup(groups: readonly GroupFields[]): {
  readonly groups: GroupFields[];
  readonly group: GroupFields;
} {
  const group: GroupFields = {
    key: newPartKey(),
    id: null,
    heading: '',
    items: [{ key: newPartKey(), id: null, text: '' }],
  };
  return { groups: [...groups, group], group };
}

/** A group the person chose from a paste: its heading (or none) and the words of each part, exactly as pasted. */
export interface ChosenGroup {
  readonly heading: string | null;
  readonly items: readonly string[];
}

/**
 * The pasted groups added after what is there. A first pasted group with no heading carries on the recipe's last group;
 * every other becomes a group of its own. A group left with no parts and no heading adds nothing.
 */
export function appendPasted(
  groups: readonly GroupFields[],
  pasted: readonly ChosenGroup[],
): GroupFields[] {
  const next = groups.map((group) => ({ ...group, items: [...group.items] }));
  pasted.forEach((chosen, index) => {
    const items = chosen.items.map((text) => ({ key: newPartKey(), id: null, text }));
    if (chosen.heading === null && index === 0 && next.length > 0) {
      const last = next[next.length - 1];
      // A blank part left at the end (an "Add a line" not typed in) is filled first rather than left in the middle.
      while (last.items.length > 0 && isBlank(last.items[last.items.length - 1].text)) {
        last.items.pop();
      }
      last.items.push(...items);
      return;
    }
    if (chosen.heading === null && items.length === 0) {
      return;
    }
    next.push({ key: newPartKey(), id: null, heading: chosen.heading ?? '', items });
  });
  return next;
}

/**
 * A removed part put back where it was (an undo): in its group at its old place, or at the end of the last group when its
 * group has gone too. It comes back with no id, as a new part: by now the server may have removed its row.
 */
export function restoreItem(
  groups: readonly GroupFields[],
  groupKey: string,
  index: number,
  part: PartFields,
): GroupFields[] {
  const back: PartFields = { ...part, id: null };
  const target = groups.findIndex((group) => group.key === groupKey);
  if (target < 0 && groups.length === 0) {
    return [{ key: groupKey, id: null, heading: '', items: [back] }];
  }
  const at = target < 0 ? groups.length - 1 : target;
  return groups.map((group, g) =>
    g === at
      ? {
          ...group,
          items: [
            ...group.items.slice(0, Math.min(index, group.items.length)),
            back,
            ...group.items.slice(Math.min(index, group.items.length)),
          ],
        }
      : group,
  );
}

/** A removed group put back at its old place, as a new group with new parts (see `restoreItem`). */
export function restoreGroup(
  groups: readonly GroupFields[],
  index: number,
  group: GroupFields,
): GroupFields[] {
  const back: GroupFields = {
    ...group,
    id: null,
    items: group.items.map((item) => ({ ...item, id: null })),
  };
  const at = Math.min(index, groups.length);
  return [...groups.slice(0, at), back, ...groups.slice(at)];
}

/** The groups without the parts and groups whose keys are given: undoing an addition. */
export function withoutKeys(
  groups: readonly GroupFields[],
  keys: ReadonlySet<string>,
): GroupFields[] {
  return groups
    .filter((group) => !keys.has(group.key))
    .map((group) => ({ ...group, items: group.items.filter((item) => !keys.has(item.key)) }));
}

/** Every key in the groups, of groups and parts alike. */
export function keysOf(groups: readonly GroupFields[]): Set<string> {
  return new Set(groups.flatMap((group) => [group.key, ...group.items.map((item) => item.key)]));
}

/** How many parts there are, across every group. */
export function countItems(groups: readonly GroupFields[]): number {
  return groups.reduce((sum, group) => sum + group.items.length, 0);
}

/** A field error's path once placed on a part by its key (`ingredients.item.<key>`), or on the section (`ingredients`). */
export function partSlot(
  kind: PartKind,
  place?: { readonly group?: string; readonly item?: string },
) {
  if (place?.item !== undefined) {
    return `${kind}.item.${place.item}`;
  }
  if (place?.group !== undefined) {
    return `${kind}.group.${place.group}`;
  }
  return kind;
}

const PART_PATH = /^(ingredientGroups|stepGroups)(?:\[(\d+)\](?:\.(?:lines|steps)\[(\d+)\])?)?/;

/**
 * Field errors at the save's slots (`ingredientGroups[0].lines[2].originalText`) moved onto the parts the save sent
 * there, by key, so each stays with its part wherever it has moved since. A path naming no slot, or a slot the keys do
 * not know, goes to its section. Every other path is left as it is.
 */
export function placePartErrors(
  errors: Readonly<Record<string, readonly string[]>>,
  keys: SaveKeys | undefined,
): Record<string, readonly string[]> {
  const placed: Record<string, readonly string[]> = {};
  for (const [path, messages] of Object.entries(errors)) {
    const match = PART_PATH.exec(path);
    let slot = path;
    if (match) {
      const kind: PartKind = match[1] === 'ingredientGroups' ? 'ingredients' : 'steps';
      const group = match[2] === undefined ? undefined : keys?.[kind][Number(match[2])];
      const item = match[3] === undefined ? undefined : group?.items[Number(match[3])];
      if (match[3] !== undefined) {
        slot = item === undefined ? kind : partSlot(kind, { item });
      } else if (match[2] !== undefined) {
        slot = group === undefined ? kind : partSlot(kind, { group: group.group });
      } else {
        slot = kind;
      }
    }
    placed[slot] = [...(placed[slot] ?? []), ...messages];
  }
  return placed;
}

/** Groups read back from a draft: every field the right shape, or nothing. */
export function restoreGroups(value: unknown): GroupFields[] | null {
  if (!Array.isArray(value)) {
    return null;
  }
  const isText = (v: unknown): v is string => typeof v === 'string';
  const isId = (v: unknown): v is string | null => v === null || isText(v);
  const groups: GroupFields[] = [];
  for (const raw of value as unknown[]) {
    if (typeof raw !== 'object' || raw === null) {
      return null;
    }
    const group = raw as Record<string, unknown>;
    if (
      !isText(group['key']) ||
      !isId(group['id']) ||
      !isText(group['heading']) ||
      !Array.isArray(group['items'])
    ) {
      return null;
    }
    const items: PartFields[] = [];
    for (const rawItem of group['items'] as unknown[]) {
      if (typeof rawItem !== 'object' || rawItem === null) {
        return null;
      }
      const item = rawItem as Record<string, unknown>;
      if (!isText(item['key']) || !isId(item['id']) || !isText(item['text'])) {
        return null;
      }
      items.push({ key: item['key'], id: item['id'], text: item['text'] });
    }
    groups.push({ key: group['key'], id: group['id'], heading: group['heading'], items });
  }
  return groups;
}
