import { Component, InjectionToken, inject } from '@angular/core';
import {
  bootstrapApplication,
  BootstrapContext,
  provideClientHydration,
} from '@angular/platform-browser';
import { renderApplication } from '@angular/platform-server';
import { provideServerRendering } from '@angular/ssr';
import { existsSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { PageDataDocument, PrintPage, RecipeCard } from '../page-data/generated/page-data';
import { pageDataExamples } from '../page-data/generated/page-data.examples';
import { PrintPageView } from './print-page';

/*
 * A recipe's print page, golden (PP7.9, RND-008, ARCH-005): each state rendered on the server exactly as a reader's
 * request renders it, and compared byte for byte with `golden/print.<state>.html`. Approved by reading, as the post's
 * are: a state with no file writes it and fails; nothing rewrites a file. The browser run (e2e-site/print-page.e2e.ts)
 * shows these files with the served sheet, on screen and on paper.
 */

const GOLDEN = 'projects/pantrypress-site/src/app/post/golden';
const example = pageDataExamples.print as PageDataDocument;
const examplePrint = example.page as PrintPage;

function withCard(changes: Partial<RecipeCard>): PageDataDocument {
  return { ...example, page: { ...examplePrint, card: { ...examplePrint.card, ...changes } } };
}

const STATES: Readonly<Record<string, PageDataDocument>> = {
  'print.full': example,
  // A recipe with everything a card can carry, so the sheet is shown every part it must lay out on paper.
  'print.whole': withCard({
    image: (pageDataExamples.post as PageDataDocument & { page: { featuredImage: unknown } }).page
      .featuredImage as RecipeCard['image'],
    summary: 'Bright and silky, with a shell that stays crisp.',
    author: 'Robin Baker',
    equipment: ['9-inch tart pan', 'Pie weights'],
    notes: ['Keeps three days in the fridge.'],
    courses: ['Dessert'],
    cuisines: ['French'],
    diets: ['Vegetarian'],
    allergens: ['Eggs', 'Milk', 'Wheat'],
    nutrition: {
      servingSize: '1 slice',
      facts: [{ nutrient: 'calories', amount: '320', unit: 'kcal' }],
    },
  }),
  // A card whose anchor is not an anchor's: its parts name no heading, exactly as on a post.
  'print.anchor-refused': withCard({ anchor: 'main' }),
  'print.other-language': {
    ...example,
    site: { ...example.site, locale: 'fr-FR' },
  },
  // An address page data should never hold: another host, so the foot says it and leads nowhere.
  'print.other-site': {
    ...example,
    page: { ...examplePrint, postUrl: 'https://other.example/lemon-tart/' },
  },
};

const STATE = new InjectionToken<PageDataDocument>('golden print state');

@Component({
  selector: 'pps-golden-print',
  imports: [PrintPageView],
  template: `<pps-print-page [document]="document" />`,
})
class GoldenPrint {
  protected readonly document = inject(STATE);
}

const DOCUMENT =
  '<!doctype html><html lang="en"><head><title>PantryPress</title></head>' +
  '<body><pps-golden-print></pps-golden-print></body></html>';

function render(document: PageDataDocument): Promise<string> {
  return renderApplication(
    (context: BootstrapContext) =>
      bootstrapApplication(
        GoldenPrint,
        {
          providers: [
            provideServerRendering(),
            provideClientHydration(),
            { provide: STATE, useValue: document },
          ],
        },
        context,
      ),
    { document: DOCUMENT, url: '/lemon-tart/print' },
  );
}

/** The page's `main` and everything in it, ending in one newline. */
function main(html: string): string {
  const start = html.indexOf('<main id="main"');
  const end = html.indexOf('</main>');
  expect(start, 'the page’s main').toBeGreaterThan(-1);
  return `${html.slice(start, end + '</main>'.length)}\n`;
}

const lf = (text: string): string => text.replace(/\r\n/g, '\n');

describe('the print page, rendered on the server', () => {
  const rendered = new Map<string, string>();

  beforeAll(async () => {
    for (const [name, document] of Object.entries(STATES)) {
      rendered.set(name, main(await render(document)));
    }
  });

  it('renders the same bytes twice (ARCH-005)', async () => {
    for (const [name, document] of Object.entries(STATES)) {
      expect(main(await render(document)), name).toBe(rendered.get(name));
    }
  });

  it('matches its golden files, writing only a missing one', () => {
    const written: string[] = [];
    const differ: string[] = [];
    for (const [name, html] of rendered) {
      const file = `${GOLDEN}/${name}.html`;
      if (!existsSync(file)) {
        writeFileSync(file, html);
        written.push(name);
        continue;
      }
      const golden = lf(readFileSync(file, 'utf8'));
      if (golden !== html) {
        differ.push(`${name}\n--- golden\n${golden}--- rendered\n${html}`);
      }
    }
    expect(written, 'new golden files: read each, then commit it').toEqual([]);
    expect(differ, 'rendered markup no longer matches its golden file').toEqual([]);
  });

  it('keeps no golden file for a state that is gone', () => {
    const files = readdirSync(GOLDEN)
      .filter((file) => file.startsWith('print.') && file.endsWith('.html'))
      .map((file) => file.slice(0, -'.html'.length));
    expect(files.filter((name) => !rendered.has(name))).toEqual([]);
  });

  it('writes no script, inline style, or event attribute', () => {
    for (const [name, html] of rendered) {
      expect(html, name).not.toMatch(
        /<script|<style|\sstyle=|\son[a-z]+=|_ngcontent|_nghost|ng-reflect/i,
      );
    }
  });

  it('is the card and nothing else: no frame, no post, no controls', () => {
    for (const [name, html] of rendered) {
      expect(html, name).toContain('<section class="pps-recipe"');
      for (const absent of [
        'pps-header',
        'pps-footer',
        'pps-skip',
        'pps-prose',
        'pps-recipe__tools',
        'pps-recipe__actions',
        'data-slot',
        'Jump to recipe',
      ]) {
        expect(html, `${name}: ${absent}`).not.toContain(absent);
      }
    }
  });

  it('nothing on it wakes: the page is paper’s, so no part of it listens', () => {
    for (const [name, html] of rendered) {
      expect(html, name).not.toContain('jsaction');
      expect(html, name).not.toContain('ngb=');
    }
  });

  it('shows the size page data names, and no way to change it (ARCH-005)', () => {
    const full = rendered.get('print.full')!;
    // The example's default is its 1× as written; its other sizes are page data's and never reach the paper.
    expect(full).toContain('<li> 1 cup crumble topping ');
    for (const other of ['½ cup crumble topping', '2 cups crumble topping']) {
      expect(full, other).not.toContain(other);
    }
    // Nothing to press: the controls that change a size are a post's, and a query string may change no page (ARCH-005).
    expect(full).not.toContain('aria-pressed');
    expect(full).not.toContain('Size');
    expect(full).not.toContain('Cook mode');
  });

  it('switches the photo with the browser’s own checkbox, checked, and no script', () => {
    const whole = rendered.get('print.whole')!;
    expect(whole).toContain('<input type="checkbox" checked="" id="print-photo">');
    expect(whole).toMatch(/<label for="print-photo"[^>]*>Include the photo<\/label>/);
    expect(whole).toContain('pps-recipe__photo');
    // A recipe with no photo is offered no switch: a labelled control that can do nothing is a promise the page breaks.
    expect(rendered.get('print.full')!).not.toContain('print-photo');
  });

  it('says what the page is for, since it holds no script to print with', () => {
    expect(rendered.get('print.full')!).toContain(
      '<p class="pps-print__note">This page holds the recipe on its own. Print it with your ' +
        'browser’s print command.</p>',
    );
  });

  it('heads the page with the recipe’s name, the one top-level heading on it', () => {
    for (const [name, html] of rendered) {
      expect(html.match(/<h1/g), name).toHaveLength(1);
      expect(html, name).toMatch(/<h1 class="pps-recipe__title"/);
      // Its parts step up with it, so a reader moving by heading never meets a level that was skipped.
      expect(html, name).not.toContain('<h3 class="pps-recipe__part" ');
    }
    expect(rendered.get('print.full')!).toContain(
      '<h2 class="pps-recipe__part" id="recipe-1-ingredients">',
    );
  });

  it('says at its foot where the recipe came from, and leads back to it on screen', () => {
    const full = rendered.get('print.full')!;
    // The address reads without its scheme on paper; the link keeps the whole of it.
    expect(full).toContain('<span>From</span> Plum crumble —');
    expect(full).toContain(
      '<a href="https://apple-pie.pantrypress.app/plum-crumble/">' +
        'apple-pie.pantrypress.app/plum-crumble/</a>',
    );
  });

  it('says an address it may not lead to as words, never as a link', () => {
    const elsewhere = rendered.get('print.other-site')!;
    expect(elsewhere).toContain('other.example/lemon-tart/');
    expect(elsewhere).not.toContain('<a href');
  });

  it('writes a card part’s id only under an anchor', () => {
    const full = rendered.get('print.full')!;
    expect(full).toContain('<h1 class="pps-recipe__title" id="recipe-1-title">');
    expect(full).toContain('id="recipe-1-ingredients"');
    const refused = rendered.get('print.anchor-refused')!;
    expect(refused).toMatch(/<h1 class="pps-recipe__title">/);
    expect(refused).not.toContain('pps-recipe__part" id=');
    for (const [name, html] of rendered) {
      const ids = [...html.matchAll(/\sid="([^"]*)"/g)].map((match) => match[1]);
      const allowed = /^(?:main|print-photo|recipe-\d+(?:-[a-z0-9]+)*)$/;
      expect(
        ids.filter((id) => !allowed.test(id)),
        name,
      ).toEqual([]);
      expect(new Set(ids).size, `${name}: every id once`).toBe(ids.length);
    }
  });

  it('marks its own English words as English on a site in another language', () => {
    const french = rendered.get('print.other-language')!;
    expect(french).toContain('<span lang="en">From</span>');
    expect(french).toContain('<p class="pps-print__note" lang="en">');
    expect(rendered.get('print.full')!).not.toContain('lang="en"');
  });
});
