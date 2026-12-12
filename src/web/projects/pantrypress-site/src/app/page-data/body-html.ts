import {
  Directive,
  ElementRef,
  PLATFORM_ID,
  Renderer2,
  effect,
  inject,
  input,
} from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { HtmlSegment, PageHtmlSegment } from './generated/page-data';

/**
 * The one place the public site inserts HTML (RND-002, PP7.3): a page-data HTML segment, which the allow-list sanitizer
 * made when page data was built, set as its element's content as it is - and only a segment of page data, never a string
 * from anywhere else. Angular's own `[innerHTML]` sanitizer would take out what the allow-list keeps on purpose (a video's
 * frame, a photo's `srcset`, `loading`), and binding `[innerHTML]` at all brings that sanitizer into every page's bundle
 * (about 4 KB of RND-007's budget), so the content is set through the renderer instead. Writing HTML any other way, and
 * `bypassSecurityTrust*`, are lint errors in every other file.
 *
 * Hydrating, the server's HTML is already in place and is kept: writing the same string again would rebuild every node -
 * reloading a video's frame, repainting the page's largest photo (RND-006). A later segment is written as usual.
 */
@Directive({ selector: '[ppsBodyHtml]' })
export class BodyHtml {
  readonly segment = input.required<HtmlSegment | PageHtmlSegment>({ alias: 'ppsBodyHtml' });

  constructor() {
    const element = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const renderer = inject(Renderer2);
    const browser = isPlatformBrowser(inject(PLATFORM_ID));
    let first = true;
    effect(() => {
      const html = this.segment().html;
      const serverRendered = first && browser && element.hasChildNodes();
      first = false;
      if (!serverRendered) {
        renderer.setProperty(element, 'innerHTML', html);
      }
    });
  }
}
