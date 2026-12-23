import { Component, InjectionToken, inject } from '@angular/core';
import {
  bootstrapApplication,
  BootstrapContext,
  provideClientHydration,
} from '@angular/platform-browser';
import { renderApplication } from '@angular/platform-server';
import { provideServerRendering } from '@angular/ssr';
import { existsSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import {
  BodySegment,
  CardVariant,
  Image,
  PageDataDocument,
  PostPage,
  RecipeCard,
  RecipeCardSegment,
} from '../page-data/generated/page-data';
import { pageDataExamples } from '../page-data/generated/page-data.examples';
import { FEATURED_IMAGE_SIZES } from './post-head';
import { PostPageView } from './post-page';
import { CARD_IMAGE_SIZES } from './recipe-card';

/*
 * The post page, golden (PP7.6, ARCH-005): each state rendered on the server exactly as a reader's request renders it -
 * hydration on, so the `hydrate never` blocks render and their markers are what readers get - and compared byte for byte
 * with `golden/<state>.html`: the page's `main` and everything in it. Approved by reading, as the frame's are (PP7.5):
 * a state with no file writes it and fails; nothing rewrites a file. Each state is an application of its own, so adding
 * one never renumbers another. The browser run (e2e-site/post-page.e2e.ts) shows these files with the served sheet.
 *
 * The body's HTML below is written as the block renderer writes it (BlockHtmlRenderer, PP7.3), so the page is shown
 * every block a post can hold.
 */

const GOLDEN = 'projects/pantrypress-site/src/app/post/golden';
const ANCHORS_SOURCE = '../PantryPress.Domain/Modules/Rendering/Business/BodyAnchors.cs';
const RENDERER_SOURCE = '../PantryPress.Domain/Modules/Rendering/Business/BlockHtmlRenderer.cs';

/** A `const string` of the block renderer, read from its C# source, so the page and the body never disagree. */
function rendererConstant(name: string): string {
  const found = new RegExp(`const string ${name} = "([^"]+)";`).exec(
    readFileSync(RENDERER_SOURCE, 'utf8'),
  );
  if (found === null) {
    throw new Error(`BlockHtmlRenderer.${name} in the C# source`);
  }
  return found[1];
}

const example = pageDataExamples.post as PageDataDocument;
const examplePost = example.page as PostPage;
const plain = pageDataExamples.postWithoutRecipe as PageDataDocument;
const card = examplePost.body.find(
  (segment) => segment.kind === 'recipe-card',
) as RecipeCardSegment;
const exampleCard = card.card;

/** The example's body with one card in place of its own, so a card's own state is shown in a whole page. */
function withCard(changes: Partial<RecipeCard>): PageDataDocument {
  return withPost({
    body: [examplePost.body[0], { kind: 'recipe-card', card: { ...exampleCard, ...changes } }],
  });
}

/** The index of the example card's first variant in a unit system, or in a size, for a card shown at that default. */
function variantAt(matches: (variant: CardVariant) => boolean): number {
  const index = exampleCard.variants.findIndex(matches);
  expect(index, 'a variant the example holds').toBeGreaterThan(-1);
  return index;
}

function withPost(changes: Partial<PostPage>, from: PageDataDocument = example): PageDataDocument {
  return { ...from, page: { ...(from.page as PostPage), ...changes } };
}

const photo = (name: string, width: number, height: number, sizes: string): string =>
  '<picture>' +
  `<source type="image/avif" srcset="/media/f1/${name}-640.avif 640w, /media/f1/${name}-1280.avif 1280w" sizes="${sizes}">` +
  `<source type="image/webp" srcset="/media/f1/${name}-640.webp 640w, /media/f1/${name}-1280.webp 1280w" sizes="${sizes}">` +
  `<img src="/media/f1/${name}-1280.jpg" srcset="/media/f1/${name}-640.jpg 640w, /media/f1/${name}-1280.jpg 1280w" ` +
  `sizes="${sizes}" width="${width}" height="${height}" alt="" loading="lazy">` +
  '</picture>';
const PHOTO = rendererConstant('PhotoSizes');
const GALLERY = rendererConstant('GalleryPhotoSizes');

const everyBlock: BodySegment[] = [
  {
    kind: 'html',
    html:
      '<p>Start with <strong>cold</strong> butter, <em>very</em> cold, and read ' +
      '<a href="https://example.com/pastry">a good pastry guide</a> first.</p>' +
      '<h2 id="the-shell">The shell</h2>' +
      '<ul><li>Flour</li><li>Butter<ul><li>Cubed</li></ul></li></ul>' +
      '<ol start="3"><li>Rub in the butter.</li><li>Add the water.</li></ol>' +
      '<blockquote><p>Cold hands make the best pastry.</p></blockquote>' +
      '<aside class="tip"><p><strong>Tip</strong></p><p>Chill the bowl too.</p></aside>' +
      `<figure class="image">${photo('dough', 1280, 853, PHOTO).replace('alt=""', 'alt="A ball of pastry dough"')}</figure>` +
      '<h3 id="blind-baking">Blind baking</h3>' +
      '<aside class="note"><p><strong>Note</strong></p><p>Use dried beans as weights.</p></aside>' +
      `<figure class="gallery">${photo('shell', 1280, 960, GALLERY)}${photo('beans', 1280, 960, GALLERY)}</figure>` +
      '<hr>',
  },
  card,
  {
    kind: 'html',
    html:
      '<figure class="video"><iframe src="https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ" ' +
      'title="Video from YouTube" loading="lazy" allow="autoplay; encrypted-media; fullscreen; picture-in-picture" ' +
      'referrerpolicy="strict-origin-when-cross-origin" ' +
      'sandbox="allow-scripts allow-same-origin allow-presentation allow-popups allow-popups-to-escape-sandbox">' +
      '</iframe></figure><p>Serve it cold.</p>',
  },
];

const decorative: Image = { ...examplePost.featuredImage!, alt: '' };

interface State {
  readonly document: PageDataDocument;
}

const STATES: Readonly<Record<string, State>> = {
  'post.full': { document: example },
  'post.without-recipe': { document: plain },
  'post.every-block': { document: withPost({ body: everyBlock }) },
  'post.decorative-image': { document: withPost({ featuredImage: decorative }) },
  'post.jump-without-card': { document: withPost({ jumpToRecipe: 'recipe-9' }) },
  'post.words-escaped': {
    document: withPost({
      title: 'Tart & <b>pie</b>',
      excerpt: '"Quoted" <i>words</i>',
      byline: 'Robin <Baker>',
      breadcrumbs: [
        { label: 'Home', href: '/' },
        { label: 'Script', href: 'javascript:alert(1)' },
        { label: 'Pies & <tarts>', href: '/category/pies/' },
      ],
    }),
  },
  'post.other-language': {
    document: { ...example, site: { ...example.site, locale: 'fr-FR' } },
  },
  'post.long-words': {
    document: withPost({
      title: 'Applepieandcrumbleandcustardandeverythingbakedinbetween',
      excerpt: 'Bakesforeveryseasonandeveryreasonandeverykitchenonearth',
      byline: 'Robinbakerandfriendsfromtheverylongestkitchen',
      breadcrumbs: [
        { label: 'Home', href: '/' },
        { label: 'Dessertsandpuddingsandeverythingsweetafterdinner', href: '/category/sweet/' },
      ],
      body: [
        {
          kind: 'html',
          html:
            '<p><a href="https://www.example.com/averylongaddresswithnobreaksinitatallwhatsoever">' +
            'https://www.example.com/averylongaddresswithnobreaksinitatallwhatsoever</a></p>' +
            '<h2 id="applepieandcrumbleandcustard">Applepieandcrumbleandcustardandeverythingbakedinbetween</h2>',
        },
        card,
      ],
    }),
  },
  // A card with nothing optional in it: no photo, summary, author, equipment, note, nutrition, or filing, and one
  // unnamed group of each kind (PP7.7's no-nutrition case).
  'post.card-plain': {
    document: withCard({
      summary: null,
      image: null,
      author: null,
      times: { prep: null, cook: null, additional: null, total: null },
      variants: [
        {
          ...exampleCard.variants[exampleCard.defaultVariant],
          yield: null,
          ingredientGroups: [
            {
              heading: null,
              lines: [
                { text: '2 cups flour', unscaled: null, isRounded: false, isConverted: false },
              ],
            },
          ],
        },
      ],
      defaultVariant: 0,
      steps: [
        {
          units: exampleCard.variants[exampleCard.defaultVariant].units,
          groups: [{ heading: null, steps: [{ text: 'Mix it.', isConverted: false }] }],
        },
      ],
      equipment: [],
      notes: [],
      courses: [],
      cuisines: [],
      diets: [],
      allergens: [],
      nutrition: null,
      video: null,
    }),
  },
  // A size that changes the amounts: the lines it could not change say so, and a rounded amount and yield say so.
  'post.card-unscaled': {
    document: withCard({
      defaultVariant: variantAt((v) => v.factor.value === '2' && v.units === 'as-written'),
      variants: exampleCard.variants.map((variant) =>
        variant.factor.value === '2' && variant.units === 'as-written'
          ? {
              ...variant,
              yield: { text: '16 servings', isRounded: true },
              ingredientGroups: [
                {
                  heading: null,
                  lines: [
                    {
                      text: '2 ½ cups all-purpose flour',
                      unscaled: null,
                      isRounded: true,
                      isConverted: false,
                    },
                    {
                      text: 'zest of 2 lemons',
                      unscaled: 'unparsed',
                      isRounded: false,
                      isConverted: false,
                    },
                    {
                      text: '1 cup (240 ml) cream',
                      unscaled: 'other-amounts',
                      isRounded: false,
                      isConverted: false,
                    },
                  ],
                },
              ],
            }
          : variant,
      ),
    }),
  },
  // Named groups on both sides: the step numbers start again in each, as a recipe's own parts are read.
  'post.card-groups': {
    document: withCard({
      steps: exampleCard.steps.map((set) => ({
        ...set,
        groups: [
          { heading: 'The shell', steps: set.groups[0].steps.slice(0, 2) },
          { heading: 'The filling', steps: set.groups[0].steps.slice(2) },
        ],
      })),
    }),
  },
  // A metric default: the steps shown are the metric set, with their temperatures converted (RCP-005).
  'post.card-metric': {
    document: withCard({ defaultVariant: variantAt((v) => v.units === 'metric') }),
  },
  // A print address page data should never hold: another host, so the card shows no print link at all.
  'post.print-refused': {
    document: withCard({ printHref: 'https://other.example/print/' }),
  },
  'post.card-anchor-refused': {
    document: withPost({
      jumpToRecipe: 'main',
      body: [
        examplePost.body[0],
        {
          kind: 'recipe-card',
          card: { ...(card.kind === 'recipe-card' ? card.card : ({} as never)), anchor: 'main' },
        },
      ],
    }),
  },
};

const STATE = new InjectionToken<State>('golden post state');

@Component({
  selector: 'pps-golden-page',
  imports: [PostPageView],
  template: `<pps-post-page [document]="state.document" />`,
})
class GoldenPage {
  protected readonly state = inject(STATE);
}

const DOCUMENT =
  '<!doctype html><html lang="en"><head><title>PantryPress</title></head>' +
  '<body><pps-golden-page></pps-golden-page></body></html>';

function render(state: State): Promise<string> {
  return renderApplication(
    (context: BootstrapContext) =>
      bootstrapApplication(
        GoldenPage,
        {
          providers: [
            provideServerRendering(),
            provideClientHydration(),
            { provide: STATE, useValue: state },
          ],
        },
        context,
      ),
    { document: DOCUMENT, url: '/' },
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

describe('the post page, rendered on the server', () => {
  const rendered = new Map<string, string>();

  beforeAll(async () => {
    for (const [name, state] of Object.entries(STATES)) {
      rendered.set(name, main(await render(state)));
    }
  });

  it('renders the same bytes twice (ARCH-005)', async () => {
    for (const [name, state] of Object.entries(STATES)) {
      expect(main(await render(state)), name).toBe(rendered.get(name));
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
    // The print page's own states share this folder and have a spec of their own (print-golden.spec.ts).
    const files = readdirSync(GOLDEN)
      .filter((file) => file.startsWith('post.') && file.endsWith('.html'))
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

  it('writes the body’s HTML exactly as page data holds it', () => {
    const html = rendered.get('post.every-block')!;
    for (const segment of everyBlock) {
      if (segment.kind === 'html') {
        expect(html).toContain(segment.html);
      }
    }
  });

  it('gives an element only an id of the frame, a card, or the body’s own headings (BodyAnchors)', () => {
    const source = readFileSync(ANCHORS_SOURCE, 'utf8');
    const list = /ShellIds\s*\{\s*get;\s*\}\s*=\s*\[([\s\S]*?)\];/.exec(source);
    expect(list, 'BodyAnchors.ShellIds in the C# source').not.toBeNull();
    const shellIds = new Set([...list![1].matchAll(/"([^"]+)"/g)].map((m) => m[1]));
    const card = /^recipe-\d+(?:-[a-z0-9]+)*$/;
    for (const [name, html] of rendered) {
      const headings = new Set(
        [...html.matchAll(/<h[23] id="([^"]+)">/g)].map((m) => m[1]).filter((id) => !card.test(id)),
      );
      const ids = [...html.matchAll(/\sid="([^"]*)"/g)].map((m) => m[1]);
      const strays = ids.filter((id) => !shellIds.has(id) && !card.test(id) && !headings.has(id));
      expect(strays, name).toEqual([]);
      expect(new Set(ids).size, `${name}: every id once`).toBe(ids.length);
    }
  });

  it('is one article with one h1, the breadcrumb first and the current page last in it', () => {
    for (const [name, html] of rendered) {
      expect(html.match(/<article/g), name).toHaveLength(1);
      expect(html.match(/<h1/g), name).toHaveLength(1);
      expect(html.indexOf('aria-label="Breadcrumb"'), name).toBeLessThan(html.indexOf('<h1'));
    }
    expect(rendered.get('post.full')!).toMatch(
      /<li class="pps-crumbs__item"><span aria-current="page">Lemon tart<\/span><\/li><\/ol>/,
    );
  });

  it('leads "Jump to recipe" to the card it names, and shows none for a card the body lacks', () => {
    const full = rendered.get('post.full')!;
    expect(full).toMatch(/<a[^>]*href="#recipe-1"[^>]*>Jump to recipe<\/a>/);
    expect(full).toMatch(/<section class="pps-recipe" id="recipe-1"/);
    expect(rendered.get('post.jump-without-card')!).not.toContain('Jump to recipe');
    expect(rendered.get('post.without-recipe')!).not.toContain('Jump to recipe');
    expect(rendered.get('post.without-recipe')!).not.toContain('data-slot="rating-summary"');
  });

  it('asks for the featured image first and never lazily, with the post’s words for it', () => {
    const full = rendered.get('post.full')!;
    const hero = /<ppr-image [^>]*pps-post__hero[\s\S]*?<\/ppr-image>/.exec(full)![0];
    expect(hero).toContain('fetchpriority="high"');
    expect(hero).not.toContain('loading=');
    expect(hero).toContain('alt="A slice of lemon tart on a blue plate"');
    expect(hero).toContain('sizes="(min-width: 48rem) 45rem, 100vw"');
    expect(rendered.get('post.decorative-image')!).toMatch(/<img[^>]*alt=""[^>]*fetchpriority/);
    expect(rendered.get('post.without-recipe')!).not.toContain('<ppr-image');
  });

  it('dates the post in the site’s words, with the instant a machine reads', () => {
    const full = rendered.get('post.full')!;
    expect(full).toContain('<time datetime="2026-12-01T14:00:00Z">December 1, 2026</time>');
    // One space between each word and what follows it, and between the byline's parts, which a line break in the
    // template would not keep: read without the sheet, they never run together.
    expect(full).toContain('<span>By</span> Robin Baker</span>');
    expect(full).toContain('<span>Published</span> <time');
    expect(full).toContain('<span>Updated</span> <time');
    const byline = /<p class="pps-post__byline">([\s\S]*?)<\/p>/.exec(full)![1];
    expect(
      byline
        .replace(/<[^>]+>/g, '')
        .replace(/\s+/g, ' ')
        .trim(),
    ).toBe('By Robin Baker Published December 1, 2026 Updated December 8, 2026');
    expect(full).toContain('<time datetime="2026-12-08T09:30:00Z">December 8, 2026</time>');
    expect(rendered.get('post.without-recipe')!).not.toContain('Updated');
    expect(rendered.get('post.without-recipe')!).not.toMatch(/>By</);
  });

  it('writes page data’s words as words, and a breadcrumb only to a page it may lead to', () => {
    const html = rendered.get('post.words-escaped')!;
    expect(html).toContain('Tart &amp; &lt;b&gt;pie&lt;/b&gt;');
    expect(html).toContain('"Quoted" &lt;i&gt;words&lt;/i&gt;');
    expect(html).toContain('Robin &lt;Baker&gt;');
    expect(html).toContain('Pies &amp; &lt;tarts&gt;');
    expect(html).not.toMatch(/javascript:|unsafe:|<b>|<i>/);
  });

  it('marks its own English words as English on a site in another language', () => {
    const french = rendered.get('post.other-language')!;
    for (const words of ['By', 'Published', 'Updated']) {
      expect(french, words).toContain(`<span lang="en">${words}</span>`);
    }
    expect(french).toMatch(/<a[^>]*lang="en"[^>]*>Jump to recipe<\/a>/);
    expect(rendered.get('post.full')!).not.toContain('lang="en"');
  });

  it('leaves each later phase an empty place', () => {
    const full = rendered.get('post.full')!;
    for (const slot of ['rating-summary', 'ad-after-card', 'reviews']) {
      expect(full, slot).toContain(`<div data-slot="${slot}" class="pps-slot"></div>`);
    }
  });

  it('places the after-card ad right after the first card, and nowhere on a post without one', () => {
    const full = rendered.get('post.full')!;
    const card = full.indexOf('</pps-recipe-slot>');
    const ad = full.indexOf('data-slot="ad-after-card"');
    expect(ad).toBeGreaterThan(card);
    expect(full.slice(card, ad)).not.toMatch(/<(?:p|div class="pps-prose"|aside)/);
    expect(full.match(/data-slot="ad-after-card"/g)).toHaveLength(1);
    expect(rendered.get('post.without-recipe')!).not.toContain('ad-after-card');
  });

  it('numbers each step group from one, and gives every list its list role', () => {
    const groups = rendered.get('post.card-groups')!;
    expect(groups.match(/<ol role="list" class="pps-recipe__steps">/g)).toHaveLength(2);
    expect(groups).toContain('<h4 class="pps-recipe__group">The shell</h4>');
    expect(groups).toContain('<h4 class="pps-recipe__group">The filling</h4>');
    for (const [name, html] of rendered) {
      const lists = html.match(/<[uo]l [^>]*class="pps-recipe__[a-z]+"[^>]*>/g) ?? [];
      expect(
        lists.filter((list) => !list.includes('role="list"')),
        name,
      ).toEqual([]);
    }
  });

  it('shows no print link for an address that is not this site’s own page', () => {
    expect(rendered.get('post.full')!).toContain('href="/lemon-tart/print/"');
    expect(rendered.get('post.print-refused')!).not.toContain('pps-recipe__actions');
    expect(rendered.get('post.print-refused')!).not.toContain('other.example');
  });

  it('writes a card’s id only in an anchor’s form, and jumps only to one', () => {
    const refused = rendered.get('post.card-anchor-refused')!;
    expect(refused).toMatch(/<section class="pps-recipe">/);
    expect(refused).not.toContain('id="main"><');
    expect(refused.match(/\sid="main"/g)).toHaveLength(1);
    expect(refused).not.toContain('Jump to recipe');
    // With no anchor the card's parts name no heading either: an id is written only under a real anchor (PP7.7).
    expect(refused).toMatch(/<h3 class="pps-recipe__part">/);
    expect(refused).not.toContain('pps-recipe__part" id=');
    expect(refused).toMatch(/<h2 class="pps-recipe__title">/);
  });

  it('shows the card at the one size and unit system page data names, and no other (RND-003)', () => {
    const full = rendered.get('post.full')!;
    // 1× as written, the no-JS default: its own lines, and none of the sizes beside it.
    expect(full).toContain('<li> 1 ¼ cups all-purpose flour ');
    for (const other of ['⅝ cup all-purpose flour', '2 ½ cups all-purpose flour', '16 servings']) {
      expect(full, other).not.toContain(other);
    }
    const ingredients = full.slice(
      full.indexOf('id="recipe-1-ingredients"'),
      full.indexOf('id="recipe-1-steps"'),
    );
    expect(ingredients.match(/class="pps-recipe__lines"/g)).toHaveLength(2);
    // The steps shown are the shown variant's own unit system: as written here, metric there.
    expect(full).toContain('bake the shell at 375°F');
    expect(rendered.get('post.card-metric')!).toContain('bake the shell at 190°C');
    expect(rendered.get('post.card-metric')!).not.toContain('375°F');
  });

  it('says a line was not scaled only where the size would have changed it', () => {
    // 1× as written: the example's unparsed line is shown with nothing said about it.
    expect(rendered.get('post.full')!).toContain('<li> zest of 2 lemons <!--container--></li>');
    const unscaled = rendered.get('post.card-unscaled')!;
    expect(unscaled).toContain('(not scaled)');
    expect(unscaled).toContain('(not scaled: it has another amount)');
    expect(unscaled).toContain('(rounded)');
    // Each flag is a word apart from the line it is about, read aloud or copied.
    expect(unscaled).toContain(
      '<li> 2 ½ cups all-purpose flour <span class="pps-recipe__flag">(rounded)</span>',
    );
    expect(unscaled).toContain('<dd> 16 servings <span class="pps-recipe__flag">(rounded)</span>');
  });

  it('shows nutrition and dietary labels only as entered, never without the disclaimer (RND-004)', () => {
    const full = rendered.get('post.full')!;
    expect(full).toContain('<dt>Serving size</dt><dd>1 slice</dd>');
    expect(full).toContain('<dt>Calories</dt><dd>320 kcal</dd>');
    expect(full).toContain('<dt>Contains</dt><dd>Eggs, Milk, Wheat</dd>');
    // Only the three nutrients entered, and nothing worked out from them (RCP-006).
    expect(
      full.match(/<dl class="pps-recipe__nutrition">[\s\S]*?<\/dl>/)![0].match(/<dt>/g),
    ).toHaveLength(4);
    expect(full).not.toContain('Protein');
    expect(full).toContain(
      '<p class="pps-recipe__disclaimer">Nutrition is per serving, shown exactly as it was ' +
        "entered. Diet and allergen labels are the author's own. PantryPress does not work them " +
        'out or check them.</p>',
    );
    const plain = rendered.get('post.card-plain')!;
    expect(plain).not.toContain('pps-recipe__nutrition');
    expect(plain).not.toContain('pps-recipe__disclaimer');
    expect(plain).not.toContain('pps-recipe__meta');
    expect(plain).not.toContain('pps-recipe__times');
  });

  it('shows the card’s photo lazily, at the card’s own width', () => {
    const photo = /<ppr-image [^>]*pps-recipe__photo[\s\S]*?<\/ppr-image>/.exec(
      rendered.get('post.full')!,
    )![0];
    expect(photo).toContain('loading="lazy"');
    expect(photo).not.toContain('fetchpriority');
    expect(photo).toContain(`sizes="${CARD_IMAGE_SIZES}"`);
    expect(rendered.get('post.card-plain')!.match(/<ppr-image/g)).toHaveLength(1);
  });

  it('leaves the card’s static parts rendered and never hydrating, and its controls ready to wake', () => {
    for (const [name, html] of rendered) {
      // The top of the post and every part of the body never hydrate, so no part of them listens (PP7.6, PP7.7).
      const head = /<pps-post-head>[\s\S]*?<\/pps-post-head>/.exec(html)?.[0] ?? '';
      expect(head, name).not.toContain('jsaction');
      const prose = html.match(/<div class="pps-prose">[\s\S]*?<\/div>/g) ?? [];
      for (const part of prose) {
        expect(part, name).not.toContain('jsaction');
      }
    }
    // The controls are the one part that wakes, and only when a reader uses one (PP7.8).
    const full = rendered.get('post.full')!;
    expect(full).toMatch(/<pps-recipe-controls[^>]*jsaction/);
    expect(full.match(/jsaction/g)!.length).toBeGreaterThan(1);
    // Every other part of the card is inside a block that never hydrates, so its own markup carries no listener.
    for (const part of ['pps-recipe__foot', 'pps-recipe__meta', 'pps-recipe__disclaimer']) {
      expect(full, part).toContain(part);
    }
  });

  it('shows the featured image at the width the body’s photos are shown', () => {
    expect(FEATURED_IMAGE_SIZES).toBe(rendererConstant('PhotoSizes'));
  });
});
