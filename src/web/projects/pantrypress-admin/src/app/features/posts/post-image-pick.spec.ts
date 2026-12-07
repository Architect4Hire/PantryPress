import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import axe from 'axe-core';
import { MediaClient } from '../../core/media/media-client';
import { MEDIA_LIBRARY, type MediaItem } from '../../core/media/media-library';
import type { PostImage } from '../../core/posts/posts-client';
import { PostImagePick } from './post-image-pick';

const PHOTOS: readonly MediaItem[] = [
  { id: 'p1', name: 'Pie on a rack', width: 1600, height: 1067, altText: 'A pie cooling' },
  { id: 'p2', name: 'Sliced apples', width: 1200, height: 1200, altText: null },
];

@Component({
  imports: [PostImagePick, ReactiveFormsModule],
  template: `<main>
    <ppa-post-image-pick
      kind="featured"
      siteSlug="apple-pie"
      [formControl]="featured"
      [error]="error()"
    />
    <ppa-post-image-pick kind="pinnable" siteSlug="apple-pie" [formControl]="pinnable" />
  </main>`,
})
class Host {
  readonly featured = new FormControl<PostImage | null>(null);
  readonly pinnable = new FormControl<PostImage | null>({
    mediaId: 'p2',
    alt: 'Apple pie, step by step',
  });
  readonly error = signal<string | null>(null);
}

let restore: () => void = () => undefined;

beforeEach(() => {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  const had = { showModal: proto['showModal'], close: proto['close'] };
  proto['showModal'] = function (this: HTMLDialogElement) {
    this.setAttribute('open', '');
  };
  proto['close'] = function (this: HTMLDialogElement) {
    if (this.hasAttribute('open')) {
      this.removeAttribute('open');
      this.dispatchEvent(new Event('close'));
    }
  };
  restore = () => {
    proto['showModal'] = had.showModal;
    proto['close'] = had.close;
  };
});

afterEach(() => restore());

async function mount() {
  TestBed.configureTestingModule({
    providers: [
      {
        provide: MEDIA_LIBRARY,
        useValue: {
          list: () =>
            Promise.resolve({ ok: true, status: 200, value: { items: PHOTOS, nextCursor: null } }),
        },
      },
      {
        provide: MediaClient,
        useValue: {
          previewUrl: (slug: string, id: string) => `/api/v1/sites/${slug}/media/${id}/preview`,
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(Host);
  const root = fixture.nativeElement as HTMLElement;
  document.body.append(root);
  const settle = async () => {
    for (let i = 0; i < 3; i += 1) {
      await fixture.whenStable();
      fixture.detectChanges();
      await new Promise((resolve) => setTimeout(resolve));
    }
  };
  await settle();
  const button = (name: string, within: ParentNode = root) => {
    const found = [...within.querySelectorAll<HTMLButtonElement>('button')].find(
      (b) => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name,
    );
    if (!found) {
      throw new Error(`No ${name} button.`);
    }
    return found;
  };
  return { fixture, root, settle, button, host: fixture.componentInstance };
}

describe("a post's featured and Pinterest images (PP6.9)", () => {
  it("chooses a photo, offers its own words, and keeps the post's", async () => {
    const { root, settle, button, host } = await mount();
    const choose = button('Choose featured image');
    expect(choose.getAttribute('data-field')).toBe('featuredImage');

    choose.click();
    await settle();
    const dialog = root.querySelector<HTMLDialogElement>('dialog[open]')!;
    expect(dialog.textContent).toContain('Choose the featured image');
    [...dialog.querySelectorAll('label')]
      .find((l) => l.textContent?.includes('Pie on a rack'))!
      .querySelector('input')!
      .click();
    await settle();
    expect(dialog.querySelector('textarea')!.value).toBe('A pie cooling');
    button('Add photo', dialog).click();
    await settle();

    expect(host.featured.value).toEqual({ mediaId: 'p1', alt: 'A pie cooling' });
    const words = root.querySelector<HTMLTextAreaElement>('textarea[data-field="featuredImage"]')!;
    expect(root.querySelector('img')?.getAttribute('src')).toBe(
      '/api/v1/sites/apple-pie/media/p1/preview',
    );
    words.value = 'A lattice-top apple pie';
    words.dispatchEvent(new Event('input'));
    expect(host.featured.value).toEqual({ mediaId: 'p1', alt: 'A lattice-top apple pie' });
  });

  it('removes an image by a button, and focus waits on the choose button', async () => {
    const { root, settle, button, host } = await mount();
    expect(
      root.querySelector<HTMLTextAreaElement>('textarea[data-field="pinnableImage"]')?.value,
    ).toBe('Apple pie, step by step');
    button('Remove pinterest image').click();
    await settle();

    expect(host.pinnable.value).toBeNull();
    expect(document.activeElement).toBe(button('Choose Pinterest image'));
  });

  it("shows a refusal beside the image, and goes read-only when the form can't be changed", async () => {
    const { settle, button, host, root } = await mount();
    host.error.set('Choose a featured image readers see at the top of the post.');
    await settle();
    const choose = button('Choose featured image');
    expect(root.textContent).toContain(
      'Choose a featured image readers see at the top of the post.',
    );
    expect(choose.getAttribute('aria-describedby')).toBeTruthy();

    host.featured.disable();
    host.pinnable.disable();
    await settle();
    expect(button('Choose featured image').disabled).toBe(true);
    expect(
      root.querySelector<HTMLTextAreaElement>('textarea[data-field="pinnableImage"]')?.readOnly,
    ).toBe(true);
    expect(() => button('Remove pinterest image')).toThrow();
    expect(
      (
        await axe.run(root.querySelector('main')!, {
          rules: { 'color-contrast': { enabled: false } },
        })
      ).violations,
    ).toEqual([]);
  });
});
