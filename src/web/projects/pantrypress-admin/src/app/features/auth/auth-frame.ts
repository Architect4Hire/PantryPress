import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  input,
  viewChild,
} from '@angular/core';
import { authPhoto, AuthPhotoId } from './auth-photos';

/** What the browser is told about the photo's shown width, so it fetches the smallest rendition that fills it. */
const PHOTO_SIZES = '(min-width: 56rem) 52vw, 100vw';

/**
 * The page every account screen sits in (PP3.8): the screen in one column - the logo linking home, the screen's one
 * `h1`, an optional lead line, and the screen's own content - beside a food photograph with a line of the product's
 * voice over it. The heading takes focus when the screen opens and again when it moves to another step, so a screen
 * reader hears where it is; a refusal that marks fields moves focus to the first of them, whose error is read with it.
 * The home link is a document load, never a router link: the gateway decides '/' for a signed-in visitor (frontend.md).
 *
 * - The photograph is decoration (`alt=""`), and the line over it sits in a labelled `aside` after `main` in the
 *   document, so a screen reader meets the screen first; the grid draws it on the left. It holds no link or control,
 *   so tab order is the screen's alone. Its words stay readable over any photo: the scrim under them is measured
 *   against a white photo (tokens.spec.ts).
 * - Below 56rem the photo becomes a short band over the column and the line over it shortens to the headline, so the
 *   form stays near the top on a phone.
 * - No skip link: nothing comes before `main` to skip.
 */
@Component({
  selector: 'ppa-auth-frame',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="auth">
      <main class="panel">
        <div class="column">
          <a class="brand" href="/">
            <picture>
              <source
                media="(prefers-color-scheme: dark)"
                srcset="
                  /images/brand/logo-dark-160.webp 160w,
                  /images/brand/logo-dark-320.webp 320w
                "
                sizes="6.5rem"
                width="160"
                height="131"
              />
              <img
                class="logo"
                src="/images/brand/logo-160.webp"
                srcset="/images/brand/logo-160.webp 160w, /images/brand/logo-320.webp 320w"
                sizes="6.5rem"
                width="160"
                height="125"
                alt="PantryPress home"
              />
            </picture>
          </a>
          <div class="intro">
            <h1 id="auth-heading" class="heading" tabindex="-1" #title>{{ heading() }}</h1>
            @if (lead(); as lead) {
              <p class="lead">{{ lead }}</p>
            }
          </div>
          <div class="content" role="region" aria-labelledby="auth-heading">
            <ng-content />
          </div>
        </div>
      </main>
      <aside class="story" aria-label="About PantryPress">
        <picture>
          <source type="image/avif" [srcset]="photo().avif" [sizes]="sizes" />
          <source type="image/webp" [srcset]="photo().webp" [sizes]="sizes" />
          <img
            class="photo"
            [src]="photo().jpeg"
            [width]="photo().width"
            [height]="photo().height"
            [attr.data-photo]="photo().id"
            alt=""
            decoding="async"
          />
        </picture>
        <div class="words">
          <p class="kicker">For food bloggers</p>
          <p class="headline">A beautiful home for every recipe you share.</p>
          <p class="dek">
            Write your posts and recipe cards in one place, and publish them to a fast site of your
            own.
          </p>
        </div>
      </aside>
    </div>
  `,
  styleUrl: './auth-frame.css',
})
export class AuthFrame {
  readonly heading = input.required<string>();
  /** A line under the heading that welcomes or orients, such as "Welcome back." Never instructions a form needs. */
  readonly lead = input<string>();
  /** Which food photograph the screen shows; each account screen has its own. */
  readonly photoId = input<AuthPhotoId>(12);

  protected readonly photo = computed(() => authPhoto(this.photoId()));
  protected readonly sizes = PHOTO_SIZES;

  private readonly element = viewChild.required<ElementRef<HTMLElement>>('title');
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  constructor() {
    this.focusHeading();
  }

  /** Moves focus to the heading once the step it names has been drawn. */
  focusHeading(): void {
    afterNextRender(() => this.element().nativeElement.focus(), { injector: this.injector });
  }

  /**
   * Moves focus to the first field marked invalid once the refusal has been drawn, so its error - which the field
   * describes itself by - is heard. A refusal tied to no field is a notice, and a notice of danger is an alert.
   */
  focusFirstInvalid(): void {
    afterNextRender(
      () => this.host.nativeElement.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(),
      { injector: this.injector },
    );
  }
}
