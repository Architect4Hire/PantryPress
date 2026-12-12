import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BodyHtml } from './body-html';
import { HtmlSegment } from './generated/page-data';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [BodyHtml],
  template: `<div [ppsBodyHtml]="segment()"></div>`,
})
class Host {
  readonly segment = signal<HtmlSegment>({ kind: 'html', html: '' });
}

// What hydration finds: the element already holds what the server rendered.
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [BodyHtml],
  template: `<div [ppsBodyHtml]="segment()"><p>from the server</p></div>`,
})
class Hydrating {
  readonly segment = signal<HtmlSegment>({ kind: 'html', html: '<p>from the server</p>' });
}

describe('BodyHtml', () => {
  function render(html: string) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.segment.set({ kind: 'html', html });
    fixture.detectChanges();
    return fixture.nativeElement.querySelector('div') as HTMLElement;
  }

  it('inserts a segment exactly as page data holds it, the allow-list’s video frame and photo included', () => {
    const html =
      '<h2 id="the-shell">The shell</h2>' +
      '<figure class="image"><picture><source type="image/avif" srcset="/media/a/640.avif 640w" sizes="100vw">' +
      '<img src="/media/a/640.jpg" width="640" height="427" alt="A pie" loading="lazy"></picture></figure>' +
      '<aside class="tip"><p><strong>Tip</strong></p><p>Keep it cold.</p></aside>' +
      '<figure class="video"><iframe src="https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ" title="Video from YouTube" ' +
      'loading="lazy" allow="autoplay; encrypted-media; fullscreen; picture-in-picture" ' +
      'referrerpolicy="strict-origin-when-cross-origin" ' +
      'sandbox="allow-scripts allow-same-origin allow-presentation allow-popups allow-popups-to-escape-sandbox">' +
      '</iframe></figure>';

    expect(render(html).innerHTML).toBe(html);
  });

  it('changes with its segment', () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.segment.set({ kind: 'html', html: '<p>one</p>' });
    fixture.detectChanges();
    fixture.componentInstance.segment.set({ kind: 'html', html: '<p>two</p>' });
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('div')?.innerHTML).toBe(
      '<p>two</p>',
    );
  });

  it('keeps what the server rendered when it hydrates, so no frame reloads and no photo repaints', () => {
    const fixture = TestBed.createComponent(Hydrating);
    fixture.detectChanges();
    const element = (fixture.nativeElement as HTMLElement).querySelector('div') as HTMLElement;
    const serverParagraph = element.firstChild;

    expect(element.innerHTML).toBe('<p>from the server</p>');
    expect(element.firstChild).toBe(serverParagraph);

    fixture.componentInstance.segment.set({ kind: 'html', html: '<p>later</p>' });
    fixture.detectChanges();
    expect(element.innerHTML).toBe('<p>later</p>');
  });
});
