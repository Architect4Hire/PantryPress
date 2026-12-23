import { DOCUMENT } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import {
  CardIngredientLine,
  CardSteps,
  CardUnits,
  CardVariant,
  PageDataDocument,
  PostPage,
  RecipeCard,
} from '../page-data/generated/page-data';
import { pageDataExamples } from '../page-data/generated/page-data.examples';
import { RecipeControls } from './recipe-controls';
import {
  NO_SCRIPT_NOTE,
  NO_SCRIPT_NOTE_COOK_ONLY,
  SCREEN_STAYS_ON,
  UNSCALED_WORDS,
} from './recipe-words';

/*
 * The recipe card's controls (PP7.8, RND-003, ARCH-008): what they offer, which precomputed variant each pair of keys
 * picks, and that nothing is ever worked out in the browser. Cook mode's wake lock is checked against a stand-in for the
 * browser's, since no browser API may be touched while the server renders.
 */

const example = pageDataExamples.post as PageDataDocument;
const EXAMPLE_CARD = (
  (example.page as PostPage).body.find((s) => s.kind === 'recipe-card') as { card: RecipeCard }
).card;

function line(text: string, changes: Partial<CardIngredientLine> = {}): CardIngredientLine {
  return { text, unscaled: null, isRounded: false, isConverted: false, ...changes };
}

function variant(
  value: string,
  units: CardUnits,
  lines: CardIngredientLine[],
  changes: Partial<CardVariant> = {},
): CardVariant {
  return {
    factor: { value, text: `${value}×` },
    servings: null,
    units,
    yield: { text: '8 servings', isRounded: false },
    ingredientGroups: [{ heading: null, lines }],
    ...changes,
  };
}

function steps(units: CardUnits, texts: string[]): CardSteps {
  return {
    units,
    groups: [{ heading: null, steps: texts.map((text) => ({ text, isConverted: false })) }],
  };
}

const BARE: RecipeCard = {
  ...EXAMPLE_CARD,
  defaultVariant: 0,
  variants: [variant('1', 'as-written', [line('2 cups flour')])],
  steps: [steps('as-written', ['Mix it.'])],
};

function render(card: RecipeCard, anchor: string | null = 'recipe-1', locale = 'en-US') {
  const fixture = TestBed.createComponent(RecipeControls);
  fixture.componentRef.setInput('card', card);
  fixture.componentRef.setInput('anchor', anchor);
  fixture.componentRef.setInput('locale', locale);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const texts = (selector: string) =>
    [...element.querySelectorAll(selector)].map((node) =>
      node.textContent?.replace(/\s+/g, ' ').trim(),
    );
  /** A control's buttons, as a reader meets them: the words shown, and whether each reads as pressed. */
  const pills = (label: string) => {
    const group = [...element.querySelectorAll('.pps-recipe__tool')].find(
      (tool) => tool.querySelector('.pps-recipe__tool-label')?.textContent?.trim() === label,
    );
    return [...(group?.querySelectorAll('button') ?? [])].map((button) => ({
      label: button.firstChild?.textContent?.trim(),
      spoken: button.querySelector('.pps-recipe__spoken')?.textContent,
      pressed: button.getAttribute('aria-pressed'),
    }));
  };
  const press = async (label: string, words: string) => {
    const button = pills(label).findIndex((pill) => pill.label === words);
    expect(button, `${label}: ${words}`).toBeGreaterThan(-1);
    const group = [...element.querySelectorAll('.pps-recipe__tool')].find(
      (tool) => tool.querySelector('.pps-recipe__tool-label')?.textContent?.trim() === label,
    )!;
    [...group.querySelectorAll('button')][button].click();
    await fixture.whenStable();
  };
  return { fixture, element, texts, pills, press };
}

describe('the recipe card’s controls', () => {
  it('offers every size the card holds once, however many unit systems carry it', () => {
    const { pills } = render(EXAMPLE_CARD);
    expect(pills('Size')).toEqual([
      { label: '½×', spoken: 'half size', pressed: 'false' },
      { label: '1×', spoken: 'original size', pressed: 'true' },
      { label: '2×', spoken: 'double', pressed: 'false' },
      { label: '3×', spoken: 'triple', pressed: 'false' },
      // A size the blogger asked for by number already reads as what it is, so it carries no words of its own.
      { label: '12 servings', spoken: undefined, pressed: 'false' },
    ]);
  });

  it('offers only the unit systems its variants really carry, in the contract’s order', () => {
    expect(render(EXAMPLE_CARD).pills('Units')).toEqual([
      { label: 'As written', spoken: undefined, pressed: 'true' },
      { label: 'US', spoken: 'US customary', pressed: 'false' },
      { label: 'Metric', spoken: undefined, pressed: 'false' },
    ]);
    const { element } = render({
      ...EXAMPLE_CARD,
      variants: EXAMPLE_CARD.variants.filter((v) => v.units !== 'us'),
    });
    expect(
      [...element.querySelectorAll('.pps-recipe__tool')]
        .map((tool) => tool.querySelector('.pps-recipe__tool-label')?.textContent?.trim())
        .filter((label) => label === 'Units'),
    ).toEqual(['Units']);
    expect(element.textContent).not.toContain('US customary');
  });

  it('shows no control a reader could not use', () => {
    // One size and one unit system is nothing to switch between, so neither group is offered.
    const { element } = render(BARE);
    expect(element.querySelector('.pps-recipe__tool-label')).toBeNull();
    // Cook mode is still offered, because it is about the screen and not about the recipe - and it is still a button a
    // press cannot answer without JavaScript, so it is still explained.
    expect(element.querySelector('.pps-recipe__cook')).not.toBeNull();
    expect(element.querySelector('noscript')?.textContent?.trim()).toBe(NO_SCRIPT_NOTE_COOK_ONLY);
  });

  it('starts on the variant the server rendered, and switches to a precomputed one (RND-003)', async () => {
    const { texts, pills, press } = render(EXAMPLE_CARD);
    expect(texts('.pps-recipe__lines li')).toEqual([
      '1 ¼ cups all-purpose flour',
      '½ cup cold butter, cubed',
      '1 cup lemon juice',
      'zest of 2 lemons',
    ]);

    await press('Size', '2×');
    expect(pills('Size').map((p) => p.pressed)).toEqual([
      'false',
      'false',
      'true',
      'false',
      'false',
    ]);
    expect(texts('.pps-recipe__lines li')).toEqual([
      '2 ½ cups all-purpose flour',
      '1 cup cold butter, cubed',
      '2 cups lemon juice',
      'zest of 2 lemons (not scaled)',
    ]);
    expect(texts('.pps-recipe__times dd')).toContain('16 servings');

    // The other control keeps its own choice: 2× stays pressed, and the amounts are the metric 2× that was already made.
    await press('Units', 'Metric');
    expect(pills('Size').map((p) => p.pressed)).toEqual([
      'false',
      'false',
      'true',
      'false',
      'false',
    ]);
    expect(pills('Units').map((p) => p.pressed)).toEqual(['false', 'false', 'true']);
    expect(texts('.pps-recipe__lines li')).toEqual([
      '300 g all-purpose flour (rounded)',
      '225 g cold butter, cubed (rounded)',
      '475 ml lemon juice (rounded)',
      'zest of 2 lemons (not scaled)',
    ]);
    expect(texts('.pps-recipe__steps li')[1]).toContain('190°C');
  });

  it('says why a line is as written in the words of what the chosen variant would have done', async () => {
    const lines = [
      line('line 0', { unscaled: 'unparsed' }),
      line('line 1', { unscaled: 'other-amounts' }),
    ];
    const card: RecipeCard = {
      ...BARE,
      defaultVariant: 0,
      variants: [
        variant('1', 'as-written', lines),
        variant('2', 'as-written', lines),
        variant('1', 'metric', lines),
      ],
      steps: [steps('as-written', ['Mix it.']), steps('metric', ['Mix it.'])],
    };
    const { texts, press } = render(card);
    // 1× as written: nothing was going to change, so nothing is said.
    expect(texts('.pps-recipe__lines li')).toEqual(['line 0', 'line 1']);
    await press('Size', '2×');
    expect(texts('.pps-recipe__lines li')).toEqual([
      `line 0 ${UNSCALED_WORDS.unparsed.scaled}`,
      `line 1 ${UNSCALED_WORDS['other-amounts'].scaled}`,
    ]);
    await press('Size', '1×');
    await press('Units', 'Metric');
    expect(texts('.pps-recipe__lines li')).toEqual([
      `line 0 ${UNSCALED_WORDS.unparsed.converted}`,
      `line 1 ${UNSCALED_WORDS['other-amounts'].converted}`,
    ]);
  });

  it('tells a size a custom number of servings apart from the factor it shares', async () => {
    // 16 servings of a recipe that makes 8 is the same factor as 2×, and a different thing to offer.
    const double = variant('2', 'as-written', [line('4 cups flour')]);
    const sixteen = variant('2', 'as-written', [line('4 cups flour, for 16')], {
      servings: 16,
      factor: { value: '2', text: '16 servings' },
    });
    const { pills, texts, press } = render({
      ...BARE,
      defaultVariant: 0,
      variants: [variant('1', 'as-written', [line('2 cups flour')]), double, sixteen],
    });
    expect(pills('Size').map((p) => p.label)).toEqual(['1×', '2×', '16 servings']);
    await press('Size', '16 servings');
    expect(texts('.pps-recipe__lines li')).toEqual(['4 cups flour, for 16']);
    await press('Size', '2×');
    expect(texts('.pps-recipe__lines li')).toEqual(['4 cups flour']);
  });

  it('does not take an ask that names no variant page data holds', async () => {
    // A card carrying 2× as written but not in metric: asking for metric at 2× leaves the reader where they were.
    const { texts, pills, press } = render({
      ...BARE,
      defaultVariant: 0,
      variants: [
        variant('1', 'as-written', [line('2 cups flour')]),
        variant('2', 'as-written', [line('4 cups flour')]),
        variant('1', 'metric', [line('250 g flour')]),
      ],
      steps: [steps('as-written', ['Mix it.']), steps('metric', ['Mix it.'])],
    });
    await press('Size', '2×');
    await press('Units', 'Metric');
    expect(texts('.pps-recipe__lines li')).toEqual(['4 cups flour']);
    expect(pills('Size').map((p) => p.pressed)).toEqual(['false', 'true']);
    expect(pills('Units').map((p) => p.pressed)).toEqual(['true', 'false']);
  });

  it('pairs the steps with the shown variant’s units, falling back to the blogger’s own', async () => {
    const { texts, press } = render({
      ...BARE,
      defaultVariant: 0,
      variants: [
        variant('1', 'as-written', [line('2 cups flour')]),
        variant('1', 'metric', [line('250 g flour')]),
      ],
      steps: [steps('as-written', ['Bake at 375°F.'])],
    });
    expect(texts('.pps-recipe__steps li')).toEqual(['Bake at 375°F.']);
    // No metric set: a recipe with ingredients and no method at all is worse than a temperature in the other system.
    await press('Units', 'Metric');
    expect(texts('.pps-recipe__lines li')).toEqual(['250 g flour']);
    expect(texts('.pps-recipe__steps li')).toEqual(['Bake at 375°F.']);
  });

  it('names each control’s label under the card’s anchor, and none without one', () => {
    const { element } = render(EXAMPLE_CARD);
    expect(
      [...element.querySelectorAll('.pps-recipe__tool-label')].map((label) => label.id),
    ).toEqual(['recipe-1-size', 'recipe-1-units']);
    for (const group of element.querySelectorAll('[role="group"]')) {
      const named = element.querySelector(`#${group.getAttribute('aria-labelledby')}`);
      expect(
        named,
        group.getAttribute('aria-labelledby') ?? 'a group with no label',
      ).not.toBeNull();
    }
    const without = render(EXAMPLE_CARD, null).element;
    expect([...without.querySelectorAll('.pps-recipe__tool-label')].map((l) => l.id)).toEqual([
      '',
      '',
    ]);
    for (const group of without.querySelectorAll('[role="group"]')) {
      expect(group.getAttribute('aria-labelledby')).toBeNull();
    }
  });

  it('says what a reader without JavaScript gets, where only they will read it', () => {
    const { element } = render(EXAMPLE_CARD);
    const noscript = element.querySelector('noscript')!;
    expect(noscript.textContent?.trim()).toBe(NO_SCRIPT_NOTE);
    // Only text: an element inside a `<noscript>` is in the template and not in the browser's DOM, so hydration would
    // find a node the server never rendered (NG0500).
    expect(noscript.children).toHaveLength(0);
    // A `<noscript>` needs no script, no inline style, and no CSP hash of its own.
    expect(element.querySelector('script, style')).toBeNull();
  });
});

/** A lock the browser has given out, which can be dropped the way a browser drops one. */
interface Sentinel {
  readonly released: boolean;
  drop(): void;
}

/**
 * A stand-in for the browser's wake lock, which no test environment has. `navigator.wakeLock` is not optional in the
 * DOM's own types, so it is reached here as a plain record: these tests stand in for a browser, not for its types.
 * Asking can be held open (`defer`), because asking a real browser is a call to the platform and not instant, and a
 * lock can be dropped as a browser drops one when the tab is hidden.
 */
function wakeLock(behaviour: 'holds' | 'refuses' | 'missing', defer = false) {
  const given: Sentinel[] = [];
  const waiting: (() => void)[] = [];
  const make = (): Sentinel => {
    const listeners: (() => void)[] = [];
    const sentinel = {
      released: false,
      release() {
        sentinel.released = true;
        return Promise.resolve();
      },
      addEventListener(_name: string, listener: () => void) {
        listeners.push(listener);
      },
      drop() {
        sentinel.released = true;
        for (const listener of listeners) {
          listener();
        }
      },
    };
    given.push(sentinel as unknown as Sentinel);
    return sentinel as unknown as Sentinel;
  };

  const browser = navigator as unknown as Record<string, unknown>;
  const had = Object.hasOwn(browser, 'wakeLock');
  const before = browser['wakeLock'];
  if (behaviour === 'missing') {
    delete browser['wakeLock'];
  } else {
    browser['wakeLock'] = {
      request: () =>
        behaviour === 'refuses'
          ? Promise.reject(new Error('no'))
          : new Promise((answer) => {
              const give = () => answer(make());
              if (defer) {
                waiting.push(give);
              } else {
                give();
              }
            }),
    };
  }
  return {
    given,
    /** Answers every ask held open so far, oldest first. */
    answer: () => {
      const asks = waiting.splice(0);
      for (const ask of asks) {
        ask();
      }
    },
    asks: () => waiting.length,
    restore: () => {
      if (had) {
        browser['wakeLock'] = before;
      } else {
        delete browser['wakeLock'];
      }
    },
  };
}

describe('cook mode', () => {
  async function press(card: RecipeCard) {
    const fixture = TestBed.createComponent(RecipeControls);
    fixture.componentRef.setInput('card', card);
    fixture.componentRef.setInput('anchor', 'recipe-1');
    fixture.componentRef.setInput('locale', 'en-US');
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const cook = element.querySelector<HTMLButtonElement>('.pps-recipe__cook')!;
    const toggle = async () => {
      cook.click();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { fixture, element, cook, toggle };
  }

  it('turns on, holds the screen awake where the browser can, and says so only then', async () => {
    const lock = wakeLock('holds');
    try {
      const { element, cook, toggle } = await press(EXAMPLE_CARD);
      expect(cook.getAttribute('aria-pressed')).toBe('false');
      // The region is in the page before its words are, or a screen reader may never read them (WCAG 4.1.3).
      expect(element.querySelector('.pps-recipe__awake')?.getAttribute('role')).toBe('status');
      expect(element.querySelector('.pps-recipe__awake')?.textContent).toBe('');

      await toggle();
      expect(cook.getAttribute('aria-pressed')).toBe('true');
      expect(element.querySelector('.pps-recipe__awake')?.textContent).toBe(SCREEN_STAYS_ON);

      await toggle();
      expect(cook.getAttribute('aria-pressed')).toBe('false');
      expect(element.querySelector('.pps-recipe__awake')?.textContent).toBe('');
      expect(lock.given.map((sentinel) => sentinel.released)).toEqual([true]);
    } finally {
      lock.restore();
    }
  });

  it('is still worth pressing where the browser has no lock, and promises nothing it cannot keep', async () => {
    for (const behaviour of ['missing', 'refuses'] as const) {
      const lock = wakeLock(behaviour);
      try {
        const { fixture, element, cook, toggle } = await press(EXAMPLE_CARD);
        await toggle();
        expect(cook.getAttribute('aria-pressed'), behaviour).toBe('true');
        // Cook mode is on and the recipe is set larger; the screen is never claimed to stay on.
        expect((fixture.nativeElement as HTMLElement).getAttribute('data-cook'), behaviour).toBe(
          'on',
        );
        expect(element.querySelector('.pps-recipe__awake')?.textContent, behaviour).toBe('');
      } finally {
        lock.restore();
      }
    }
  });

  it('marks the recipe as being cooked from, which is what sets it larger', async () => {
    const lock = wakeLock('missing');
    try {
      const { fixture, toggle } = await press(EXAMPLE_CARD);
      const host = fixture.nativeElement as HTMLElement;
      expect(host.getAttribute('data-cook')).toBeNull();
      await toggle();
      expect(host.getAttribute('data-cook')).toBe('on');
      await toggle();
      expect(host.getAttribute('data-cook')).toBeNull();
    } finally {
      lock.restore();
    }
  });
});

describe('cook mode’s hold on the screen', () => {
  /** Turns cook mode on and off, with the browser's answer to each ask in the test's hands. */
  async function card(lock: ReturnType<typeof wakeLock>) {
    const fixture = TestBed.createComponent(RecipeControls);
    fixture.componentRef.setInput('card', EXAMPLE_CARD);
    fixture.componentRef.setInput('anchor', 'recipe-1');
    fixture.componentRef.setInput('locale', 'en-US');
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const cook = element.querySelector<HTMLButtonElement>('.pps-recipe__cook')!;
    return {
      fixture,
      lock,
      said: () => element.querySelector('.pps-recipe__awake')?.textContent,
      press: async () => {
        cook.click();
        await fixture.whenStable();
        fixture.detectChanges();
      },
      settle: async () => {
        lock.answer();
        await fixture.whenStable();
        fixture.detectChanges();
      },
    };
  }

  it('asks once while an ask is still out, so no lock is ever stranded', async () => {
    const lock = wakeLock('holds', true);
    try {
      const { press, settle } = await card(lock);
      // On, off, and on again, all before the browser answers the first ask - two taps at the hob.
      await press();
      expect(lock.asks()).toBe(1);
      await press();
      await press();
      expect(lock.asks(), 'a second ask would strand the first').toBe(1);

      await settle();
      // Exactly one lock was ever given, and it is the one being held.
      expect(lock.given).toHaveLength(1);
      expect(lock.given[0].released).toBe(false);
    } finally {
      lock.restore();
    }
  });

  it('lets a lock go that arrives for a reader who has turned cook mode off', async () => {
    const lock = wakeLock('holds', true);
    try {
      const { press, settle, said } = await card(lock);
      await press();
      await press();
      await settle();
      expect(lock.given).toHaveLength(1);
      expect(lock.given[0].released, 'a lock nobody is cooking by is let go').toBe(true);
      expect(said()).toBe('');
    } finally {
      lock.restore();
    }
  });

  it('takes the screen again when the reader comes back to the tab, and says so again', async () => {
    const lock = wakeLock('holds');
    try {
      const { fixture, press, said } = await card(lock);
      await press();
      expect(said()).toBe(SCREEN_STAYS_ON);

      // The browser drops the lock when the tab is hidden, and says so.
      lock.given[0].drop();
      await fixture.whenStable();
      fixture.detectChanges();
      expect(said(), 'a screen nothing is holding is never said to stay on').toBe('');

      TestBed.inject(DOCUMENT).dispatchEvent(new Event('visibilitychange'));
      await fixture.whenStable();
      fixture.detectChanges();
      expect(lock.given).toHaveLength(2);
      expect(said()).toBe(SCREEN_STAYS_ON);
    } finally {
      lock.restore();
    }
  });

  it('believes a lock’s release only while that lock is the one being held', async () => {
    const lock = wakeLock('holds');
    try {
      const { fixture, press, said } = await card(lock);
      await press();
      const first = lock.given[0];
      first.drop();
      await fixture.whenStable();
      TestBed.inject(DOCUMENT).dispatchEvent(new Event('visibilitychange'));
      await fixture.whenStable();
      fixture.detectChanges();
      expect(lock.given).toHaveLength(2);

      // The first lock's release arriving late must not clear what the second one is holding.
      first.drop();
      await fixture.whenStable();
      fixture.detectChanges();
      expect(said()).toBe(SCREEN_STAYS_ON);
    } finally {
      lock.restore();
    }
  });

  it('lets the screen go when the card goes', async () => {
    const lock = wakeLock('holds');
    try {
      const { fixture, press } = await card(lock);
      await press();
      expect(lock.given[0].released).toBe(false);
      fixture.destroy();
      await Promise.resolve();
      expect(lock.given[0].released).toBe(true);
    } finally {
      lock.restore();
    }
  });
});
