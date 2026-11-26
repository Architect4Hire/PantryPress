import {
  adoptIds,
  appendPasted,
  GroupFields,
  isBlank,
  keepKnownIds,
  keysOf,
  moveGroup,
  moveItem,
  readParts,
  restoreGroup,
  restoreGroups,
  restoreItem,
  withKnownIds,
  withoutKeys,
} from './recipe-parts';

const part = (key: string, text = key, id: string | null = null) => ({ key, id, text });
const group = (
  key: string,
  items: ReturnType<typeof part>[],
  heading = '',
  id: string | null = null,
) => ({ key, id, heading, items }) as GroupFields;

/** The list's shape as keys: each group's key and its parts' keys. */
const shape = (groups: readonly GroupFields[]) =>
  groups.map((g) => `${g.key}: ${g.items.map((i) => i.key).join(' ')}`);

describe('the recipe parts (PP4.14)', () => {
  const two = () => [
    group('A', [part('a1'), part('a2')], 'For the crust'),
    group('B', [part('b1')], 'For the filling'),
  ];

  it('saves the words exactly, leaves blank lines here, and remembers which part went where', () => {
    const read = readParts([
      group('A', [part('a1', '  2 cups flour '), part('a2', ' \u200b '), part('a3', 'salt')], '  '),
      group('B', [], 'For the top', 'g9'),
    ]);
    expect(read.inputs).toEqual([
      {
        id: null,
        heading: null,
        items: [
          { id: null, text: '  2 cups flour ' },
          { id: null, text: 'salt' },
        ],
      },
      // An empty group is a draft's work in progress, and is kept.
      { id: 'g9', heading: 'For the top', items: [] },
    ]);
    expect(read.keys).toEqual([
      { group: 'A', items: ['a1', 'a3'] },
      { group: 'B', items: [] },
    ]);
    expect(isBlank('\t\u00ad\u200b ')).toBe(true);
    expect(isBlank('½')).toBe(false);
  });

  it('moves a line within its group, and across into the next or previous group', () => {
    const down = moveItem(two(), 'a1', 'down');
    expect(shape(down!.groups)).toEqual(['A: a2 a1', 'B: b1']);
    expect(down!.to).toEqual({ group: 0, index: 1 });

    const across = moveItem(two(), 'a2', 'down');
    expect(shape(across!.groups)).toEqual(['A: a1', 'B: a2 b1']);
    expect(across!.to).toEqual({ group: 1, index: 0 });

    const back = moveItem(two(), 'b1', 'up');
    expect(shape(back!.groups)).toEqual(['A: a1 a2 b1', 'B: ']);
    expect(back!.to).toEqual({ group: 0, index: 2 });

    expect(moveItem(two(), 'a1', 'up')).toBeNull();
    expect(moveItem(two(), 'b1', 'down')).toBeNull();
    expect(moveItem(two(), 'nope', 'down')).toBeNull();
  });

  it('moves a whole group, and goes nowhere past either end', () => {
    expect(shape(moveGroup(two(), 'B', 'up')!.groups)).toEqual(['B: b1', 'A: a1 a2']);
    expect(moveGroup(two(), 'A', 'up')).toBeNull();
    expect(moveGroup(two(), 'B', 'down')).toBeNull();
  });

  it('gives the answer’s ids to the parts the save sent new, by slot, even after they moved', () => {
    const sent = [
      { group: 'A', items: ['a1', 'a2'] },
      { group: 'B', items: ['b1'] },
    ];
    const answer = [
      { id: 'G1', items: [{ id: 'L1' }, { id: 'L2' }] },
      { id: 'G2', items: [{ id: 'L3' }] },
    ];
    // While the save was on its way, a2 moved into B and a new line was typed.
    const now = [group('A', [part('a1')]), group('B', [part('a2'), part('b1'), part('new')])];
    const adopted = adoptIds(now, sent, answer);
    expect(adopted.map((g) => [g.id, ...g.items.map((i) => i.id)])).toEqual([
      ['G1', 'L1'],
      ['G2', 'L2', 'L3', null],
    ]);
    // An answer of another shape is not this save's, and gives nothing.
    expect(adoptIds(now, sent, [answer[0]])).toBe(now);
    // A part that already has an id keeps it.
    const held = [group('A', [part('a1', 'a1', 'old')], '', 'G0')];
    expect(
      adoptIds(held, [{ group: 'A', items: ['a1'] }], [{ id: 'G1', items: [{ id: 'L1' }] }])[0],
    ).toMatchObject({ id: 'G0', items: [{ id: 'old' }] });
  });

  it('never loses an id to a form that has not caught up with it', () => {
    const known = [group('A', [part('a1', 'x', 'L1')], '', 'G1')];
    const typed = [group('A', [part('a1', 'x y'), part('a2')])];
    const merged = withKnownIds(typed, known);
    expect(merged[0]).toEqual(group('A', [part('a1', 'x y', 'L1'), part('a2')], '', 'G1'));
    // Nor brings back one a save let go.
    const letGo = [group('A', [part('a1', '', null)], '', 'G1')];
    expect(
      withKnownIds([group('A', [part('a1', 'x', 'L1')], '', 'G1')], letGo)[0].items[0].id,
    ).toBeNull();
  });

  it('lets go of ids a newer copy no longer has, keeping the words as new parts', () => {
    const mine = [group('A', [part('a1', 'flour', 'L1'), part('a2', 'salt', 'L2')], '', 'G1')];
    const kept = keepKnownIds(mine, [{ id: 'G1', items: [{ id: 'L1' }] }]);
    expect(kept[0].items).toEqual([part('a1', 'flour', 'L1'), part('a2', 'salt', null)]);
    expect(keepKnownIds(mine, [])[0].id).toBeNull();
  });

  it('adds a paste after what is there: a first group with no heading carries on the last group', () => {
    const before = [group('A', [part('a1'), part('blank', '')], 'For the crust')];
    const after = appendPasted(before, [
      { heading: null, items: ['1 egg'] },
      { heading: 'For the filling', items: ['2 apples', '? some sugar'] },
    ]);
    expect(after.map((g) => [g.heading, ...g.items.map((i) => i.text)])).toEqual([
      // The blank line left at the end is filled first rather than left in the middle.
      ['For the crust', 'a1', '1 egg'],
      ['For the filling', '2 apples', '? some sugar'],
    ]);
    expect(after[1].items.every((i) => i.id === null && i.key.startsWith('n-'))).toBe(true);
    // Into an empty recipe, a group with no heading is a group of its own.
    expect(appendPasted([], [{ heading: null, items: ['salt'] }]).map((g) => g.heading)).toEqual([
      '',
    ]);
    // Undone, exactly the added parts and groups go.
    const known = keysOf(before);
    const added = new Set([...keysOf(after)].filter((k) => !known.has(k)));
    expect(shape(withoutKeys(after, added))).toEqual(['A: a1']);
  });

  it('puts a removed part or group back where it was, as new, since the server may have let it go', () => {
    const groups = two();
    const removed = groups[0].items[1];
    const without = [group('A', [part('a1')], 'For the crust'), groups[1]];
    const back = restoreItem(without, 'A', 1, { ...removed, id: 'L2' });
    expect(shape(back)).toEqual(['A: a1 a2', 'B: b1']);
    expect(back[0].items[1].id).toBeNull();
    // Its group gone too, it goes at the end of the last group.
    expect(shape(restoreItem([groups[1]], 'A', 1, removed))).toEqual(['B: b1 a2']);
    const regrouped = restoreGroup([groups[1]], 0, { ...groups[0], id: 'G1' });
    expect(shape(regrouped)).toEqual(['A: a1 a2', 'B: b1']);
    expect(regrouped[0].id).toBeNull();
  });

  it('reads groups kept on this device back only when every field is the right shape', () => {
    const kept = JSON.parse(JSON.stringify(two())) as unknown;
    expect(restoreGroups(kept)).toEqual(two());
    expect(restoreGroups([{ key: 'A', id: null, heading: '', items: [{ key: 1 }] }])).toBeNull();
    expect(restoreGroups('nope')).toBeNull();
  });
});
