import {
  changedGroups,
  differsFrom,
  EMPTY_FIELDS,
  EMPTY_NUTRITION,
  fieldErrorsFrom,
  fieldsFrom,
  NOT_A_NUMBER,
  NOT_A_TIME,
  NOT_AN_AMOUNT,
  NOT_EXACT,
  placeErrors,
  readFields,
  readKeywords,
  readLines,
  restoreFields,
  withGroups,
} from './recipe-form';
import { recipeDetail } from './recipe-fixtures.spec-helper';

describe('the recipe form (PP4.13)', () => {
  const base = recipeDetail();

  it('shows a recipe as typed text', () => {
    expect(fieldsFrom(base)).toEqual({
      title: 'Apple pie',
      summary: 'A deep-dish pie.',
      videoUrl: '',
      courses: ['dessert'],
      cuisines: ['american'],
      diets: [],
      allergens: [],
      keywords: 'pie, fall baking',
      prep: { hours: '', minutes: '30' },
      cook: { hours: '1', minutes: '15' },
      additional: { hours: '', minutes: '' },
      additionalTimeLabel: '',
      yieldLow: '8',
      yieldHigh: '',
      yieldUnit: 'servings',
      // Each part's key on screen is its id (PP4.14).
      ingredientGroups: [
        {
          key: 'g1',
          id: 'g1',
          heading: 'For the crust',
          items: [{ key: 'l1', id: 'l1', text: '2 ½ cups flour' }],
        },
      ],
      stepGroups: [
        {
          key: 's1',
          id: 's1',
          heading: '',
          items: [{ key: 'st1', id: 'st1', text: 'Make the crust.' }],
        },
      ],
      // PP4.13a: equipment a piece to a line, each note its own box, and nutrition in its shortest form.
      equipment: '9-inch pie dish',
      notes: ['Keeps two days.'],
      nutrition: { ...EMPTY_NUTRITION, servingSize: '1 slice', calories: '410.5' },
    });
  });

  it('saves every part unchanged exactly as the server gave it, with its ids', () => {
    const read = readFields(fieldsFrom(base), base);
    expect(read.ok).toBe(true);
    if (!read.ok) return;
    expect(read.keys).toEqual({
      ingredients: [{ group: 'g1', items: ['l1'] }],
      steps: [{ group: 's1', items: ['st1'] }],
    });
    expect(read.content.ingredientGroups).toEqual([
      { id: 'g1', heading: 'For the crust', lines: [{ id: 'l1', originalText: '2 ½ cups flour' }] },
    ]);
    expect(read.content.stepGroups).toEqual([
      { id: 's1', heading: null, steps: [{ id: 'st1', text: 'Make the crust.' }] },
    ]);
    expect(read.content.nutrition).toEqual(base.nutrition);
    expect(read.content.equipment).toEqual(['9-inch pie dish']);
    expect(read.content.notes).toEqual(['Keeps two days.']);
    // No parsed part of a line is ever sent (recipes.md, PP4.6).
    expect(JSON.stringify(read.content)).not.toContain('quantitySpan');
  });

  it('sends text exactly as typed, and empty text as none', () => {
    const read = readFields(
      {
        ...fieldsFrom(base),
        title: '  Apple pie ',
        summary: '   ',
        yieldUnit: '',
        videoUrl: 'https://youtu.be/x',
      },
      base,
    );
    expect(read.ok && read.content.title).toBe('  Apple pie ');
    expect(read.ok && read.content.summary).toBeNull();
    expect(read.ok && read.content.yieldUnit).toBeNull();
    expect(read.ok && read.content.videoUrl).toBe('https://youtu.be/x');
  });

  it('reads times in minutes, zero as entered and empty as none', () => {
    const read = readFields(
      {
        ...EMPTY_FIELDS,
        title: 'Toast',
        prep: { hours: '', minutes: '0' },
        cook: { hours: '1', minutes: '5' },
        additional: { hours: '', minutes: '' },
        additionalTimeLabel: 'Rising',
      },
      null,
    );
    expect(read.ok).toBe(true);
    if (!read.ok) return;
    expect([
      read.content.prepMinutes,
      read.content.cookMinutes,
      read.content.additionalMinutes,
    ]).toEqual([0, 65, null]);
    // The label goes with its time: with none it is not sent.
    expect(read.content.additionalTimeLabel).toBeNull();
  });

  it('reads a yield as an amount, a range, or none', () => {
    const yieldOf = (low: string, high: string) => {
      const read = readFields(
        { ...EMPTY_FIELDS, title: 'T', yieldLow: low, yieldHigh: high },
        null,
      );
      return read.ok ? read.content.yield : 'refused';
    };
    expect(yieldOf('', '')).toBeNull();
    expect(yieldOf('1½', '')).toEqual({
      kind: 'amount',
      low: { numerator: 3, denominator: 2 },
      high: null,
    });
    expect(yieldOf('2', '3')).toEqual({
      kind: 'range',
      low: { numerator: 2, denominator: 1 },
      high: { numerator: 3, denominator: 1 },
    });
    // Whether a range rises is the server's to say; the form passes it on.
    expect(yieldOf('3', '2')).toEqual({
      kind: 'range',
      low: { numerator: 3, denominator: 1 },
      high: { numerator: 2, denominator: 1 },
    });
    expect(yieldOf('', '3')).toEqual({
      kind: 'range',
      low: null,
      high: { numerator: 3, denominator: 1 },
    });
  });

  it('refuses only what it cannot put into the API’s form, at the API’s own paths', () => {
    const read = readFields(
      {
        ...EMPTY_FIELDS,
        title: 'T',
        yieldLow: 'eight',
        yieldHigh: '1,5',
        cook: { hours: 'one', minutes: '' },
      },
      null,
    );
    expect(read).toEqual({
      ok: false,
      errors: {
        cookMinutes: [NOT_A_TIME],
        'yield.low': [NOT_A_NUMBER],
        'yield.high': [NOT_A_NUMBER],
      },
    });
  });

  it('keeps keywords as the server holds them until they are edited', () => {
    const withComma = recipeDetail({ keywords: ['pie, deep dish', 'fall'] });
    const read = readFields(fieldsFrom(withComma), withComma);
    expect(read.ok && read.content.keywords).toEqual(['pie, deep dish', 'fall']);
    expect(readKeywords(' pie ,, fall baking,')).toEqual(['pie', 'fall baking']);
    // Edited, a stored keyword with a comma of its own stays one keyword while its words are unchanged.
    const edited = readFields(
      { ...fieldsFrom(withComma), keywords: 'pie, deep dish, fall, apples' },
      withComma,
    );
    expect(edited.ok && edited.content.keywords).toEqual(['pie, deep dish', 'fall', 'apples']);
    expect(readKeywords('pie,  deep dish', ['pie, deep dish'])).toEqual(['pie', 'deep dish']);
  });

  it('sees no change in the same recipe written two ways', () => {
    expect(differsFrom({ ...fieldsFrom(base), yieldLow: '8.0' }, base)).toBe(false);
    expect(differsFrom({ ...fieldsFrom(base), cook: { hours: '', minutes: '75' } }, base)).toBe(
      false,
    );
    expect(differsFrom({ ...fieldsFrom(base), yieldLow: '9' }, base)).toBe(true);
    expect(differsFrom({ ...fieldsFrom(base), yieldLow: 'nine' }, base)).toBe(true);
  });

  it('tracks edits by group, and lays edited groups over a newer copy', () => {
    const mine = { ...fieldsFrom(base), title: 'Mine', yieldUnit: 'slices' };
    expect(changedGroups(fieldsFrom(base), mine)).toEqual(['title', 'yield']);
    const theirs = { ...fieldsFrom(base), summary: 'Theirs', yieldLow: '10' };
    const merged = withGroups(theirs, mine, ['title', 'yield']);
    expect(merged.title).toBe('Mine');
    expect(merged.summary).toBe('Theirs');
    // A group goes whole: the yield is the person's, amount and word together.
    expect([merged.yieldLow, merged.yieldUnit]).toEqual(['8', 'slices']);
  });

  it('reads a form kept on this device back only when every field is the right shape', () => {
    const kept = JSON.parse(JSON.stringify(fieldsFrom(base))) as Record<string, unknown>;
    expect(restoreFields(kept, base)).toEqual(fieldsFrom(base));
    expect(restoreFields({ ...kept, title: 3 }, base)).toBeNull();
    expect(restoreFields({ ...kept, courses: [1] }, base)).toBeNull();
    expect(restoreFields({ ...kept, prep: { hours: '1' } }, base)).toBeNull();
    expect(
      restoreFields({ ...kept, ingredientGroups: [{ key: 'g1', id: 'g1', heading: 'x' }] }, base),
    ).toBeNull();
  });

  it('reads a form kept before PP4.14 with the recipe’s own ingredients and steps', () => {
    const kept = JSON.parse(JSON.stringify(fieldsFrom(base))) as Record<string, unknown>;
    delete kept['ingredientGroups'];
    delete kept['stepGroups'];
    kept['title'] = 'Typed before';
    expect(restoreFields(kept, base)).toEqual({ ...fieldsFrom(base), title: 'Typed before' });
    // A new recipe kept then had none.
    const fresh = restoreFields(kept, null);
    expect([fresh?.ingredientGroups, fresh?.stepGroups]).toEqual([[], []]);
  });

  it('places an error at a part’s slot on the part the save sent there, wherever it is now', () => {
    const keys = {
      ingredients: [
        { group: 'n-a', items: ['n-1', 'n-2'] },
        { group: 'g1', items: ['l1'] },
      ],
      steps: [{ group: 's1', items: ['st1'] }],
    };
    const errors = fieldErrorsFrom(
      {
        'content.ingredientGroups[0].lines[1].originalText': ['Keep this to 500 characters.'],
        'content.ingredientGroups[1].heading': ['Keep this to 100 characters.'],
        'content.ingredientGroups': ['A recipe holds up to 20 groups.'],
        'content.stepGroups[0].steps[0].text': ['Write the step.'],
        // A slot the save did not send: the section's.
        'content.stepGroups[4].steps[0].text': ['Write the step.'],
        'content.notes[0]': ['Keep this to 2,000 characters.'],
      },
      keys,
    );
    expect(placeErrors(errors)).toEqual({
      slots: {
        'ingredients.item.n-2': 'Keep this to 500 characters.',
        'ingredients.group.g1': 'Keep this to 100 characters.',
        ingredients: 'A recipe holds up to 20 groups.',
        'steps.item.st1': 'Write the step.',
        steps: 'Write the step.',
        // With no form to find the box in, a note's error is the notes' (PP4.13a).
        notes: 'Keep this to 2,000 characters.',
      },
      elsewhere: [],
    });
  });

  it('places the server’s errors under their boxes, and the rest where they can be read', () => {
    const errors = fieldErrorsFrom({
      'content.title': ['Give the recipe a title.'],
      'content.yield.high': ['Make the high end of the range more than the low end.'],
      'content.yield.low': ['Enter an amount above zero.'],
      'content.prepMinutes': ['Enter a time from 0 to 43,200 minutes.'],
      'content.keywords[3]': ['Keep this to 60 characters.'],
      'content.equipment[0]': ['Keep this to 200 characters.'],
      'content.badges': ['Choose up to three badges.'],
    });
    expect(placeErrors(errors)).toEqual({
      slots: {
        title: 'Give the recipe a title.',
        yieldHigh: 'Make the high end of the range more than the low end.',
        yieldLow: 'Enter an amount above zero.',
        prep: 'Enter a time from 0 to 43,200 minutes.',
        keywords: 'Keep this to 60 characters.',
        equipment: 'Keep this to 200 characters.',
      },
      // A part this screen has no box for.
      elsewhere: ['Choose up to three badges.'],
    });
  });
});

describe('the recipe form’s equipment, notes, and nutrition (PP4.13a)', () => {
  const base = recipeDetail();
  const nutrition = (change: Partial<typeof EMPTY_NUTRITION>) => ({
    ...fieldsFrom(base),
    nutrition: { ...EMPTY_NUTRITION, ...change },
  });

  it('reads equipment a piece to a line, exactly as typed, and an empty line as none', () => {
    expect(readLines('9-inch pie dish\n\n  \r\nRolling pin \rPastry blender')).toEqual([
      '9-inch pie dish',
      'Rolling pin ',
      'Pastry blender',
    ]);
    const read = readFields({ ...fieldsFrom(base), equipment: 'Pie dish\n\nBench scraper' }, base);
    expect(read.ok && read.content.equipment).toEqual(['Pie dish', 'Bench scraper']);
    expect(readFields({ ...fieldsFrom(base), equipment: '' }, base)).toMatchObject({
      ok: true,
      content: { equipment: [] },
    });
  });

  it('sends each note exactly as typed, line breaks and all, and an empty box as none', () => {
    const read = readFields(
      {
        ...fieldsFrom(base),
        notes: ['', 'Keeps two days.\nFreezes well. ', '   ', 'Use tart apples.'],
      },
      base,
    );
    expect(read.ok && read.content.notes).toEqual([
      'Keeps two days.\nFreezes well. ',
      'Use tart apples.',
    ]);
  });

  it('sends nutrition exactly as entered, and none when every box is empty (RCP-006)', () => {
    const read = readFields(
      nutrition({
        servingSize: '1 slice',
        calories: '380',
        fatGrams: ' 12.5 ',
        sodiumMilligrams: '0',
      }),
      base,
    );
    expect(read.ok && read.content.nutrition).toEqual({
      ...base.nutrition,
      servingSize: '1 slice',
      calories: 380,
      fatGrams: 12.5,
      sodiumMilligrams: 0,
    });
    expect(readFields(nutrition({}), base)).toMatchObject({
      ok: true,
      content: { nutrition: null },
    });
    // Serving size alone is kept as typed; the card decides what to show (PP4.9).
    const alone = readFields(nutrition({ servingSize: '1 cup' }), base);
    expect(alone.ok && alone.content.nutrition).toEqual({
      servingSize: '1 cup',
      calories: null,
      fatGrams: null,
      saturatedFatGrams: null,
      transFatGrams: null,
      unsaturatedFatGrams: null,
      cholesterolMilligrams: null,
      sodiumMilligrams: null,
      carbohydrateGrams: null,
      fiberGrams: null,
      sugarGrams: null,
      proteinGrams: null,
    });
  });

  it('leaves range and decimal places to the server, never rounding here', () => {
    const read = readFields(nutrition({ calories: '1.005', proteinGrams: '99999999' }), base);
    expect(read.ok && read.content.nutrition?.calories).toBe(1.005);
    expect(read.ok && read.content.nutrition?.proteinGrams).toBe(99999999);
    expect(readFields(nutrition({ fiberGrams: '.5' }), base)).toMatchObject({
      ok: true,
      content: { nutrition: { fiberGrams: 0.5 } },
    });
  });

  it('marks an amount it cannot read as a number at its own box, and sends nothing', () => {
    for (const typed of ['1,200', '12 g', '1e3', 'about 4', '½', '1\u200b2']) {
      expect(readFields(nutrition({ sugarGrams: typed }), base)).toEqual({
        ok: false,
        errors: { 'nutrition.sugarGrams': [NOT_AN_AMOUNT] },
      });
    }
  });

  it('refuses an amount whose digits a number cannot keep, rather than send it rounded', () => {
    for (const typed of ['0.1000000000000000001', '12345678901234567890', '9'.repeat(400)]) {
      expect(readFields(nutrition({ calories: typed }), base)).toEqual({
        ok: false,
        errors: { 'nutrition.calories': [NOT_EXACT] },
      });
    }
    // Leading and trailing zeros are the same digits.
    const same = readFields(nutrition({ calories: '0012.50', fatGrams: '3.' }), base);
    expect(same.ok && [same.content.nutrition?.calories, same.content.nutrition?.fatGrams]).toEqual(
      [12.5, 3],
    );
  });

  it('lets a minus sign through, so the server says its range in its own words', () => {
    const read = readFields(nutrition({ calories: '-5', fatGrams: '-0' }), base);
    expect(read.ok && [read.content.nutrition?.calories, read.content.nutrition?.fatGrams]).toEqual(
      [-5, 0],
    );
    expect(read.ok && Object.is(read.content.nutrition?.fatGrams, -0)).toBe(false);
  });

  it('counts invisible format characters as nothing, as the server does', () => {
    const read = readFields(
      { ...fieldsFrom(base), notes: ['\u200b', 'Kept.'], equipment: '\u200b\nPie dish' },
      base,
    );
    expect(read.ok && read.content.notes).toEqual(['Kept.']);
    expect(read.ok && read.content.equipment).toEqual(['Pie dish']);
  });

  it('quotes a long line in its error, cut short', () => {
    const long = 'A rolling pin, the long French kind without handles, tapered at both ends';
    const errors = fieldErrorsFrom({ 'content.equipment[0]': ['Keep this to 200 characters.'] });
    expect(placeErrors(errors, { ...fieldsFrom(base), equipment: long }).slots['equipment']).toBe(
      '“A rolling pin, the long French kind with…”: Keep this to 200 characters.',
    );
  });

  it('sees no change in the same amount written two ways', () => {
    expect(differsFrom(nutrition({ servingSize: '1 slice', calories: '410.50' }), base)).toBe(
      false,
    );
    expect(differsFrom(nutrition({ servingSize: '1 slice', calories: '410' }), base)).toBe(true);
    expect(differsFrom({ ...fieldsFrom(base), equipment: '9-inch pie dish\n' }, base)).toBe(false);
    expect(differsFrom({ ...fieldsFrom(base), notes: ['Keeps two days.', ''] }, base)).toBe(false);
  });

  it('tracks each as a group of its own, kept or given up whole', () => {
    const mine = {
      ...fieldsFrom(base),
      equipment: 'Pie dish',
      notes: ['Mine.'],
      nutrition: { ...fieldsFrom(base).nutrition, calories: '380' },
    };
    expect(changedGroups(fieldsFrom(base), mine)).toEqual(['equipment', 'notes', 'nutrition']);
    const theirs = { ...fieldsFrom(base), equipment: 'Skillet', notes: ['Theirs.'] };
    const merged = withGroups(theirs, mine, ['nutrition']);
    expect([merged.equipment, merged.notes, merged.nutrition.calories]).toEqual([
      'Skillet',
      ['Theirs.'],
      '380',
    ]);
  });

  it('reads a form kept before PP4.13a with the recipe’s own equipment, notes, and nutrition', () => {
    const kept = JSON.parse(JSON.stringify(fieldsFrom(base))) as Record<string, unknown>;
    delete kept['equipment'];
    delete kept['notes'];
    delete kept['nutrition'];
    kept['title'] = 'Typed before';
    expect(restoreFields(kept, base)).toEqual({ ...fieldsFrom(base), title: 'Typed before' });
    const fresh = restoreFields(kept, null);
    expect([fresh?.equipment, fresh?.notes, fresh?.nutrition]).toEqual(['', [], EMPTY_NUTRITION]);
  });

  it('reads a kept form back only when its equipment, notes, and nutrition are the right shape', () => {
    const kept = JSON.parse(JSON.stringify(fieldsFrom(base))) as Record<string, unknown>;
    expect(restoreFields(kept, base)).toEqual(fieldsFrom(base));
    expect(restoreFields({ ...kept, equipment: ['Pie dish'] }, base)).toBeNull();
    expect(restoreFields({ ...kept, notes: 'A note' }, base)).toBeNull();
    expect(restoreFields({ ...kept, notes: [1] }, base)).toBeNull();
    expect(restoreFields({ ...kept, nutrition: { calories: '380' } }, base)).toBeNull();
    expect(
      restoreFields({ ...kept, nutrition: { ...EMPTY_NUTRITION, calories: 380 } }, base),
    ).toBeNull();
  });

  it('places a note’s or a line’s error on the box or line it is about, past the empty ones', () => {
    const fields = {
      ...fieldsFrom(base),
      notes: ['First.', '', 'Second.'],
      equipment: 'Pie dish\n\nRolling pin',
    };
    const errors = fieldErrorsFrom({
      'content.notes[1]': ['Keep this to 2,000 characters.'],
      'content.equipment[1]': ['Keep this to 200 characters.'],
      'content.notes': ['A recipe can have up to 20 notes.'],
      'content.nutrition.calories': [
        'Enter an amount from 0 to 9,999,999.99, with at most two decimal places.',
      ],
      'content.nutrition.servingSize': ['Keep this to 60 characters.'],
    });
    expect(placeErrors(errors, fields)).toEqual({
      slots: {
        'notes.2': 'Keep this to 2,000 characters.',
        equipment: '“Rolling pin”: Keep this to 200 characters.',
        notes: 'A recipe can have up to 20 notes.',
        'nutrition.calories':
          'Enter an amount from 0 to 9,999,999.99, with at most two decimal places.',
        'nutrition.servingSize': 'Keep this to 60 characters.',
      },
      elsewhere: [],
    });
  });
});
