import { Component, InjectionToken, inject } from '@angular/core';
import {
  bootstrapApplication,
  BootstrapContext,
  provideClientHydration,
} from '@angular/platform-browser';
import { renderApplication } from '@angular/platform-server';
import { provideServerRendering } from '@angular/ssr';
import { existsSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { PageDataDocument, SiteData } from '../page-data/generated/page-data';
import { pageDataExamples } from '../page-data/generated/page-data.examples';
import { SiteShell, SiteSidebar } from './site-shell';

/*
 * The site's frame, golden (PP7.5, ARCH-005): each state rendered on the server exactly as a page renders it - with
 * hydration on, so the header and footer's `hydrate never` blocks render and their markers are what readers get - and
 * compared byte for byte with `golden/<state>.html`, the site root and everything in it. A file is approved by reading
 * it, as the reader primitives' are (PP7.4a):
 *
 * - A state with no file writes it and fails, so a new one is read and committed on purpose.
 * - A file is never rewritten by this spec, and nothing else writes one. A change edits the files it means to by hand,
 *   or deletes just those to have them written again (CLAUDE.md: never re-approve in bulk).
 *
 * Each state is an application of its own, so adding one never moves another's hydration numbers. The browser run
 * (e2e-site/site-shell.e2e.ts) shows these same files with the style sheet the site sends.
 */

const GOLDEN = 'projects/pantrypress-site/src/app/shell/golden';
const SHELL_IDS_SOURCE = '../PantryPress.Domain/Modules/Rendering/Business/BodyAnchors.cs';

const post = pageDataExamples.post as PageDataDocument;

function withSite(changes: Partial<SiteData>): PageDataDocument {
  return { ...post, site: { ...post.site, ...changes } };
}

function withLayout(layout: string): PageDataDocument {
  return withSite({
    theme: {
      ...post.site.theme,
      attributes: { ...post.site.theme.attributes, 'data-layout': layout },
    },
  });
}

interface State {
  readonly document: PageDataDocument;
  readonly sidebar: boolean;
}

const STATES: Readonly<Record<string, State>> = {
  'shell.full': { document: post, sidebar: false },
  'shell.sidebar': { document: post, sidebar: true },
  'shell.no-tagline': { document: withSite({ tagline: null }), sidebar: false },
  'shell.no-menus': {
    document: withSite({ navigation: { header: [], footer: [] } }),
    sidebar: false,
  },
  'shell.no-badge': { document: withSite({ madeWithPantryPress: false }), sidebar: false },
  'shell.sidebar-left': { document: withLayout('left'), sidebar: true },
  'shell.sidebar-single': { document: withLayout('single'), sidebar: true },
  'shell.words-escaped': {
    document: {
      ...withSite({
        name: 'Pie & <Crumble>',
        tagline: '"Quoted" <b>words</b>',
        navigation: {
          header: [{ label: 'Tarts & <i>pies</i>', href: '/tarts/' }],
          footer: [{ label: 'Privacy', href: '/privacy/' }],
        },
      }),
      page: { ...post.page, head: { ...post.page.head, title: '</title><script>x</script>' } },
    },
    sidebar: false,
  },
  'shell.links-refused': {
    document: withSite({
      navigation: {
        header: [
          { label: 'Script', href: 'javascript:alert(1)' },
          { label: 'Data', href: 'data:text/html,<b>x</b>' },
          { label: 'Other host', href: '//other.example/' },
          { label: 'Back slash', href: '/\\other.example/' },
          { label: 'User name', href: 'https://user@other.example/' },
          { label: 'Space', href: '/a b/' },
          { label: 'Recipes', href: '/archive/' },
        ],
        footer: [
          { label: 'Relative', href: 'about/' },
          { label: 'Instagram', href: 'https://www.instagram.com/applepie' },
          { label: 'Email', href: 'mailto:hello@applepie.example' },
        ],
      },
    }),
    sidebar: false,
  },
  'shell.long-words': {
    document: withSite({
      name: 'Applepieandcrumbleandcustardandeverythingelsethatisbaked',
      tagline: 'Bakesforeveryseasonandeveryreasonandeverykitchenonearth',
      navigation: {
        header: [{ label: 'Breakfastsandbrunchesandeverythinginbetween', href: '/brunch/' }],
        footer: [{ label: 'Accessibilitystatementandeverythingelse', href: '/access/' }],
      },
    }),
    sidebar: false,
  },
  'shell.other-language': { document: withSite({ locale: 'fr-FR' }), sidebar: false },
  'shell.attributes-filtered': {
    document: withSite({
      theme: {
        ...post.site.theme,
        attributes: {
          'data-mode': 'dark',
          'data-header': 'split',
          'data-layout': 'Right',
          'data-card': 'index" onclick="x',
          'data-btn': 'pill',
          'data-fonts': 'theme',
          'data-theme-name': 'market',
          onclick: 'alert(1)',
          style: 'color: red',
          class: 'other',
        },
      },
    }),
    sidebar: false,
  },
};

const STATE = new InjectionToken<State>('golden shell state');

@Component({
  selector: 'pps-golden-page',
  imports: [SiteShell, SiteSidebar],
  template: `
    <pps-site-shell [document]="state.document">
      <h1>Lemon tart</h1>
      <p>A sharp, silky tart with a crisp shell.</p>
      @if (state.sidebar) {
        <aside ppsSidebar>
          <h2>Hi, I'm Ada</h2>
          <p>Small-batch baking for real households.</p>
        </aside>
      }
    </pps-site-shell>
  `,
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

/** The site root and everything in it, ending in one newline. */
function siteRoot(html: string): string {
  const start = html.indexOf('<div class="site"');
  const end = html.lastIndexOf('</pps-site-shell>');
  expect(start, 'the site root').toBeGreaterThan(-1);
  return `${html.slice(start, end).trim()}\n`;
}

const lf = (text: string): string => text.replace(/\r\n/g, '\n');

describe("the site's frame, rendered on the server", () => {
  const documents = new Map<string, string>();
  const rendered = new Map<string, string>();

  beforeAll(async () => {
    for (const [name, state] of Object.entries(STATES)) {
      const html = await render(state);
      documents.set(name, html);
      rendered.set(name, siteRoot(html));
    }
  });

  it('renders the same bytes twice (ARCH-005)', async () => {
    for (const [name, state] of Object.entries(STATES)) {
      expect(siteRoot(await render(state)), name).toBe(rendered.get(name));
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
      .filter((file) => file.endsWith('.html'))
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

  it('gives an element only an id the body never takes (BodyAnchors.ShellIds)', () => {
    const source = readFileSync(SHELL_IDS_SOURCE, 'utf8');
    const list = /ShellIds\s*\{\s*get;\s*\}\s*=\s*\[([\s\S]*?)\];/.exec(source);
    expect(list, 'BodyAnchors.ShellIds in the C# source').not.toBeNull();
    const shellIds = new Set([...list![1].matchAll(/"([^"]+)"/g)].map((m) => m[1]));
    expect(shellIds.has('main')).toBe(true);
    for (const [name, html] of rendered) {
      // The page's own content (here a heading) is the body's to name; the frame's ids are everything else.
      const ids = [...html.matchAll(/\sid="([^"]*)"/g)].map((m) => m[1]);
      expect(ids, name).toEqual(['main']);
      expect(
        ids.every((id) => shellIds.has(id)),
        name,
      ).toBe(true);
    }
  });

  it('is one of each landmark, in reading order, with the skip link first', () => {
    const html = rendered.get('shell.sidebar')!;
    const order = [
      '<a href="#main" class="pps-skip">',
      '<header',
      '<main',
      '<aside',
      '<footer',
    ].map((marker) => html.indexOf(marker));
    expect(order.every((at) => at > -1)).toBe(true);
    expect([...order].sort((a, b) => a - b)).toEqual(order);
    expect(html).toContain('aria-label="Sidebar"');
    // The page and its sidebar share the body's grid; the sheet places the aside beside main (:has), not a binding.
    expect(html).toMatch(
      /<main id="main" class="pps-main">[\s\S]*<\/main><aside ppssidebar="" class="pps-sidebar"/,
    );
    for (const landmark of ['<header', '<main', '<footer']) {
      expect(html.split(landmark)).toHaveLength(2);
    }
  });

  it('writes no menu that has no items, and the badge only while the site shows it', () => {
    const bare = rendered.get('shell.no-menus')!;
    expect(bare).not.toContain('<nav');
    expect(bare).toContain('<footer');
    expect(rendered.get('shell.full')!).toContain('aria-label="Site"');
    expect(rendered.get('shell.full')!).toContain('aria-label="Footer"');
    expect(rendered.get('shell.full')!).toContain(
      '<a class="pps-badge__link" href="https://pantrypress.app/">Made with PantryPress</a>',
    );
    expect(rendered.get('shell.no-badge')!).not.toContain('Made with PantryPress');
    expect(rendered.get('shell.no-tagline')!).not.toContain('pps-brand__tagline');
  });

  it('writes page data’s words as words, the title included', () => {
    const html = rendered.get('shell.words-escaped')!;
    expect(html).toContain('Pie &amp; &lt;Crumble&gt;');
    expect(html).toContain('"Quoted" &lt;b&gt;words&lt;/b&gt;');
    expect(html).toContain('Tarts &amp; &lt;i&gt;pies&lt;/i&gt;');
    expect(html).not.toMatch(/<b>|<i>/);
    const document = documents.get('shell.words-escaped')!;
    expect(document).toContain('<title>&lt;/title&gt;&lt;script&gt;x&lt;/script&gt;</title>');
    expect(document.match(/<script/g)).toHaveLength(1); // ng-state alone
  });

  it('writes a menu link only to the site, the web, or an email address', () => {
    const html = rendered.get('shell.links-refused')!;
    const hrefs = [...html.matchAll(/class="pps-(?:nav|footer)__link" href="([^"]*)"/g)].map(
      (m) => m[1],
    );
    expect(hrefs).toEqual([
      '/archive/',
      'https://www.instagram.com/applepie',
      'mailto:hello@applepie.example',
    ]);
    expect(html).not.toMatch(/javascript:|data:|other\.example|unsafe:/);
  });

  it('marks its own English words as English on a site in another language', () => {
    const french = rendered.get('shell.other-language')!;
    expect(french).toContain('<a href="#main" class="pps-skip" lang="en">Skip to content</a>');
    expect(french).toMatch(/<p lang="en" class="pps-badge">|<p class="pps-badge" lang="en">/);
    expect(documents.get('shell.other-language')!).toMatch(/<html lang="fr-FR"/);
    expect(rendered.get('shell.full')!).not.toContain('lang=');
  });

  it('writes only the option attributes the style sheets read, and only well formed', () => {
    const root = /<div class="site"[^>]*>/.exec(rendered.get('shell.attributes-filtered')!)![0];
    expect(root).toBe('<div class="site" data-mode="dark" data-header="split" data-btn="pill">');
    const market = /<div class="site"[^>]*>/.exec(rendered.get('shell.full')!)![0];
    expect(market).toBe(
      '<div class="site" data-mode="auto" data-header="split" data-layout="right">',
    );
  });

  it("sets the page's title, the document's language, and its color scheme", () => {
    const html = documents.get('shell.full')!;
    expect(html).toMatch(/<html lang="en-US"/);
    expect(html).toContain('<title>Lemon tart with a crisp shell</title>');
    expect(html).toContain('<meta name="color-scheme" content="light dark">');
    expect(documents.get('shell.attributes-filtered')!).toContain(
      '<meta name="color-scheme" content="dark">',
    );
  });
});
