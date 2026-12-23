import { TestBed } from '@angular/core/testing';
import { CardVariant } from '../page-data/generated/page-data';
import { ServingSwitch } from './serving-switch';

function variant(
  value: string,
  text: string,
  yieldText: string | null,
  lines: string[],
): CardVariant {
  return {
    factor: { value, text },
    servings: null,
    units: 'as-written',
    yield: yieldText === null ? null : { text: yieldText, isRounded: false },
    ingredientGroups: [
      {
        heading: null,
        lines: lines.map((line) => ({
          text: line,
          unscaled: null,
          isRounded: false,
          isConverted: false,
        })),
      },
    ],
  };
}

const VARIANTS: readonly CardVariant[] = [
  variant('1', '1×', '4 servings', ['2 cups flour']),
  variant('2', '2×', '8 servings', ['4 cups flour']),
];

describe('ServingSwitch', () => {
  function render(start?: number) {
    const fixture = TestBed.createComponent(ServingSwitch);
    fixture.componentRef.setInput('anchor', 'recipe-1');
    fixture.componentRef.setInput('variants', VARIANTS);
    if (start !== undefined) {
      fixture.componentRef.setInput('start', start);
    }
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const buttons = () => [...element.querySelectorAll('button')];
    const lines = () => [...element.querySelectorAll('li')].map((li) => li.textContent);
    return { fixture, buttons, lines };
  }

  it('shows the first size, pressed, before anyone touches it', () => {
    const { buttons, lines } = render();
    expect(buttons().map((b) => [b.textContent?.trim(), b.getAttribute('aria-pressed')])).toEqual([
      ['1×', 'true'],
      ['2×', 'false'],
    ]);
    expect(lines()).toEqual(['4 servings', '2 cups flour']);
  });

  it('starts at the size it is told to', () => {
    const { buttons, lines } = render(1);
    expect(buttons().map((b) => b.getAttribute('aria-pressed'))).toEqual(['false', 'true']);
    expect(lines()).toEqual(['8 servings', '4 cups flour']);
  });

  it('switches to the precomputed size a button names, exactly as written', async () => {
    const { fixture, buttons, lines } = render();
    buttons()[1].click();
    await fixture.whenStable();
    expect(buttons().map((b) => b.getAttribute('aria-pressed'))).toEqual(['false', 'true']);
    expect(lines()).toEqual(['8 servings', '4 cups flour']);
  });

  it('names its group and labels its section for assistive technology', () => {
    const { fixture } = render();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="group"]')?.getAttribute('aria-label')).toBe('Amount');
    const section = element.querySelector('section');
    const heading = element.querySelector(`#${section?.getAttribute('aria-labelledby')}`);
    expect(heading?.textContent).toBe('Servings');
    expect(heading?.id).toBe('recipe-1-servings');
    expect(heading?.tagName).toBe('H3');
  });
});

describe('ServingSwitch with no sizes', () => {
  it('renders its heading and nothing to switch, rather than fail the page', () => {
    const fixture = TestBed.createComponent(ServingSwitch);
    fixture.componentRef.setInput('anchor', 'recipe-1');
    fixture.componentRef.setInput('variants', []);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h3')?.textContent).toBe('Servings');
    expect(element.querySelectorAll('button, li')).toHaveLength(0);
  });
});
