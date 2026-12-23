import { Component, CUSTOM_ELEMENTS_SCHEMA } from '@angular/core';
import { bootstrapApplication, BootstrapContext } from '@angular/platform-browser';
import { renderApplication } from '@angular/platform-server';
import { provideServerRendering } from '@angular/ssr';
import { existsSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { PprButton } from './button';
import { PprCard, PprCardMedia } from './card';
import { PprField, PprInput } from './field';
import { PprImage, PprImageData } from './image';
import { PprChip, PprLink } from './link';
import { PprNotice } from './notice';
import { PprPagination, PprPaginationData } from './pagination';

/*
 * The reader primitives' golden HTML (PP7.4a, ARCH-005): every state rendered on the server, as the public site renders
 * it, compared byte for byte with `golden/<state>.html`. A file is approved by reading it:
 *
 * - A state with no file writes it and fails, so a new one is read and committed on purpose.
 * - A file is never rewritten by this spec, and nothing else writes one. A change edits the files it means to by hand,
 *   or deletes just those to have them written again (CLAUDE.md: never re-approve in bulk).
 *
 * The browser run (e2e-site/reader-primitives.e2e.ts) lays these same files on a page with the style sheet the site
 * sends, and checks them with axe in both modes and for overflow at four widths. renderApplication changes the global
 * object for later jsdom specs, so a server render lives in a file of its own (the library's tests run isolated).
 */

const GOLDEN = 'projects/pantrypress-ui/themes/src/primitives/golden';

const pie: PprImageData = {
  alt: 'A lattice-topped apple pie on a cooling rack',
  width: 1200,
  height: 800,
  src: '/media/f1/pie-1200.jpg',
  sources: [
    { format: 'jpeg', srcset: '/media/f1/pie-600.jpg 600w, /media/f1/pie-1200.jpg 1200w' },
    { format: 'webp', srcset: '/media/f1/pie-600.webp 600w, /media/f1/pie-1200.webp 1200w' },
    { format: 'avif', srcset: '/media/f1/pie-600.avif 600w, /media/f1/pie-1200.avif 1200w' },
  ],
};
const crumbs: PprImageData = {
  alt: '',
  width: 640,
  height: 480,
  src: '/media/c2/crumbs-640.jpg',
  sources: [{ format: 'jpeg', srcset: '/media/c2/crumbs-640.jpg 640w' }],
};
const middle: PprPaginationData = { page: 2, pageCount: 5, previous: '/page/1', next: '/page/3' };
const first: PprPaginationData = { page: 1, pageCount: 5, previous: null, next: '/page/2' };
const single: PprPaginationData = { page: 1, pageCount: 1, previous: null, next: null };

// Each state sits in a <golden-state>, an element no primitive renders, so the split below can never cut one short.
@Component({
  selector: 'ppr-golden-page',
  schemas: [CUSTOM_ELEMENTS_SCHEMA],
  imports: [
    PprButton,
    PprCard,
    PprCardMedia,
    PprChip,
    PprField,
    PprImage,
    PprInput,
    PprLink,
    PprNotice,
    PprPagination,
  ],
  template: `
    <golden-state data-golden="button.primary">
      <button pprButton variant="primary" type="submit">Subscribe</button>
    </golden-state>
    <golden-state data-golden="button.secondary-link">
      <a pprButton href="/recipes">All recipes</a>
    </golden-state>
    <golden-state data-golden="button.pressed">
      <button pprButton aria-pressed="true">2×</button>
    </golden-state>
    <golden-state data-golden="link">
      <p>Read <a pprLink href="/about">about me</a> first.</p>
    </golden-state>
    <golden-state data-golden="chip">
      <a pprChip href="/category/pies">Pies</a>
    </golden-state>
    <golden-state data-golden="image.lazy">
      <ppr-image [image]="pie" sizes="(min-width: 900px) 720px, 100vw" />
    </golden-state>
    <golden-state data-golden="image.priority">
      <ppr-image [image]="pie" sizes="100vw" priority />
    </golden-state>
    <golden-state data-golden="image.decorative-jpeg-only">
      <ppr-image [image]="crumbs" sizes="320px" />
    </golden-state>
    <golden-state data-golden="card.with-image">
      <ppr-card href="/apple-pie" heading="Grandma's apple pie" [level]="2">
        <ppr-image pprCardMedia [image]="pie" sizes="320px" />
        <p>A flaky crust and a slow-cooked filling.</p>
      </ppr-card>
    </golden-state>
    <golden-state data-golden="card.text-only">
      <ppr-card href="/plum-tart" heading="Plum tart">
        <p><time datetime="2026-09-14">September 14, 2026</time></p>
        <a pprChip href="/category/tarts">Tarts</a>
      </ppr-card>
    </golden-state>
    <golden-state data-golden="pagination.middle">
      <ppr-pagination [pagination]="middle" />
    </golden-state>
    <golden-state data-golden="pagination.first">
      <ppr-pagination [pagination]="first" />
    </golden-state>
    <golden-state data-golden="pagination.single">
      <ppr-pagination [pagination]="single" />
    </golden-state>
    <golden-state data-golden="field.text">
      <ppr-field fieldId="name" label="Name"
        ><input pprInput name="name" autocomplete="name"
      /></ppr-field>
    </golden-state>
    <golden-state data-golden="field.hint-required">
      <ppr-field fieldId="email" label="Email" hint="We never share it." required
        ><input pprInput type="email" name="email" autocomplete="email"
      /></ppr-field>
    </golden-state>
    <golden-state data-golden="field.error">
      <ppr-field
        fieldId="email-error"
        label="Email"
        hint="We never share it."
        error="Enter an email address, like name@example.com."
        required
        ><input pprInput type="email" name="email" value="pie"
      /></ppr-field>
    </golden-state>
    <golden-state data-golden="field.textarea">
      <ppr-field fieldId="comment" label="Comment" required>
        <textarea pprInput name="comment" rows="5"></textarea>
      </ppr-field>
    </golden-state>
    <golden-state data-golden="notice.default">
      <ppr-notice heading="Thanks for subscribing"><p>Check your inbox to confirm.</p></ppr-notice>
    </golden-state>
    <golden-state data-golden="notice.highlight">
      <ppr-notice tone="highlight" heading="New: holiday baking" [level]="3"
        ><p>See <a pprLink href="/category/holiday">the holiday recipes</a>.</p></ppr-notice
      >
    </golden-state>
    <golden-state data-golden="notice.highlight-controls">
      <ppr-notice tone="highlight" heading="Get new recipes in your inbox"
        ><ppr-field
          fieldId="signup-email"
          label="Email"
          hint="One email a week."
          error="Enter an email address, like name@example.com."
          required
          ><input pprInput type="email" name="email" value="pie"
        /></ppr-field>
        <p><button pprButton type="submit">Subscribe</button></p>
        <p><a pprChip href="/category/pies">Pies</a></p>
        <ppr-pagination [pagination]="middle" label="More recipes"
      /></ppr-notice>
    </golden-state>
    <golden-state data-golden="notice.plain">
      <ppr-notice><p>Comments are closed on this post.</p></ppr-notice>
    </golden-state>
  `,
})
class GoldenPage {
  readonly pie = pie;
  readonly crumbs = crumbs;
  readonly middle = middle;
  readonly first = first;
  readonly single = single;
}

const render = () =>
  renderApplication(
    (context: BootstrapContext) =>
      bootstrapApplication(GoldenPage, { providers: [provideServerRendering()] }, context),
    {
      document:
        '<!doctype html><html lang="en"><head></head><body><ppr-golden-page></ppr-golden-page></body></html>',
    },
  );

/** Each state's markup, by its name: what sits inside its `<golden-state>`, trimmed, ending in one newline. */
function fragments(html: string): Map<string, string> {
  const found = new Map<string, string>();
  for (const match of html.matchAll(
    /<golden-state data-golden="([^"]+)">([\s\S]*?)<\/golden-state>/g,
  )) {
    found.set(match[1], `${match[2].trim()}\n`);
  }
  return found;
}

const lf = (text: string): string => text.replace(/\r\n/g, '\n');

describe('the reader primitives, rendered on the server', () => {
  let rendered = new Map<string, string>();

  beforeAll(async () => {
    rendered = fragments(await render());
  });

  it('render every state the page names', () => {
    expect(rendered.size).toBe(21);
  });

  it('render the same bytes twice (ARCH-005)', async () => {
    expect(fragments(await render())).toEqual(rendered);
  });

  it('match their golden files, writing only a missing one', () => {
    const written: string[] = [];
    const differ: string[] = [];
    for (const [name, html] of rendered) {
      const file = `${GOLDEN}/${name}.html`;
      if (!existsSync(file)) {
        writeFileSync(file, html);
        written.push(name);
        continue;
      }
      if (lf(readFileSync(file, 'utf8')) !== html) {
        differ.push(`${name}\n--- golden\n${lf(readFileSync(file, 'utf8'))}--- rendered\n${html}`);
      }
    }
    expect(written, 'new golden files: read each, then commit it').toEqual([]);
    expect(differ, 'rendered markup no longer matches its golden file').toEqual([]);
  });

  it('keep no golden file for a state that is gone', () => {
    const files = readdirSync(GOLDEN)
      .filter((file) => file.endsWith('.html'))
      .map((file) => file.slice(0, -'.html'.length));
    expect(files.filter((name) => !rendered.has(name))).toEqual([]);
  });

  it('write no script, inline style, or event attribute: nothing to hydrate', () => {
    for (const [name, html] of rendered) {
      expect(html, name).not.toMatch(
        /<script|<style|\sstyle=|\son[a-z]+=|_ngcontent|_nghost|ng-reflect/i,
      );
    }
  });

  it('give each field’s control the ids its label, hint, and error carry', () => {
    const field = rendered.get('field.error')!;
    expect(field).toContain('for="email-error"');
    expect(field).toMatch(/<input[^>]*id="email-error"/);
    expect(field).toMatch(/aria-describedby="email-error--hint email-error--error"/);
    expect(field).toMatch(/<span aria-hidden="true" class="ppr-field__required">/);
    expect(field).toMatch(/aria-invalid="true"/);
    expect(rendered.get('field.text')!).not.toContain('aria-describedby');
  });

  it('show nothing for a list of one page', () => {
    expect(rendered.get('pagination.single')!).not.toContain('<nav');
  });

  it('send the best format first, and the largest photo first in line', () => {
    const lazy = rendered.get('image.lazy')!;
    expect(lazy.indexOf('image/avif')).toBeLessThan(lazy.indexOf('image/webp'));
    expect(lazy).toContain('loading="lazy"');
    expect(lazy).not.toContain('fetchpriority');
    const priority = rendered.get('image.priority')!;
    expect(priority).toContain('fetchpriority="high"');
    expect(priority).not.toContain('loading=');
    expect(rendered.get('image.decorative-jpeg-only')!).toContain('alt=""');
  });
});
