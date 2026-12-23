import { DeferBlockBehavior, DeferBlockState } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { pageDataExamples } from '../page-data/generated/page-data.examples';
import { HelloPage } from './hello-page';

describe('HelloPage', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ deferBlockBehavior: DeferBlockBehavior.Manual });
  });

  function render(document: object) {
    const fixture = TestBed.createComponent(HelloPage);
    fixture.componentRef.setInput('document', document);
    fixture.detectChanges();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  it("renders a post's heading at once, and its words and island as two deferred blocks in the frame's two", async () => {
    const { fixture, element } = render(pageDataExamples.post);

    expect(element.querySelector('main h1')?.textContent).toBe('Lemon tart');
    // The site's frame (PP7.5) defers its header and footer; the page its words and its island.
    const blocks = await fixture.getDeferBlocks();
    expect(blocks).toHaveLength(4);

    for (const block of blocks) {
      await block.render(DeferBlockState.Complete);
    }
    expect([...element.querySelectorAll('pps-hello-body > p')].map((p) => p.textContent)).toEqual([
      'A sharp, silky tart with a crisp shell.',
      'Published December 1, 2026.',
    ]);
    // The body's sanitized HTML, inserted as page data holds it (PP7.3).
    expect(element.querySelector('pps-hello-body > div h2#the-shell')?.textContent).toBe(
      'The shell',
    );
    expect(element.querySelector('pps-hello-body > div strong')?.textContent).toBe('contrast');
    // The card's own default: 1× in the unit system it shows first, as without JavaScript.
    const pressed = element.querySelector('pps-serving-switch [aria-pressed="true"]');
    expect(pressed?.textContent?.trim()).toBe('1×');
    expect(element.querySelector('pps-serving-switch li')?.textContent).toBe('8 servings');
    // The four fixed sizes and the custom one the card offers (12 servings).
    expect(element.querySelectorAll('pps-serving-switch button')).toHaveLength(5);
    expect(element.querySelectorAll('h1')).toHaveLength(1);
    expect(element.querySelector('.site > .pps-frame > .pps-body > main#main > h1')).not.toBeNull();
    expect(element.querySelector('header .pps-brand__name')?.textContent).toBe('Apple Pie Kitchen');
    expect(element.querySelectorAll('main')).toHaveLength(1);
  });

  it('renders nothing of a post for another kind of page', () => {
    const { element } = render(pageDataExamples.error);
    expect(element.querySelector('main')?.children).toHaveLength(0);
    expect(element.querySelectorAll('main')).toHaveLength(1);
  });
});
