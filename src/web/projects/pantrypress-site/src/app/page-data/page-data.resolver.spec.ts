import { PLATFORM_ID, TransferState } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';
import { FakePageDataSource } from './fake-page-data-source';
import { PageDataDocument } from './generated/page-data';
import { pageDataExamples } from './generated/page-data.examples';
import { PageDataSource } from './page-data';
import { cardForBrowser, forBrowser, PAGE_DATA_KEY, pageDataResolver } from './page-data.resolver';

const PAGE: PageDataDocument = pageDataExamples.post;

class CountingSource extends PageDataSource {
  readonly paths: string[] = [];
  constructor(private readonly answer: PageDataDocument | null) {
    super();
  }
  override load(path: string): Promise<PageDataDocument | null> {
    this.paths.push(path);
    return Promise.resolve(this.answer);
  }
}

function resolve(url: string): Promise<PageDataDocument> {
  return TestBed.runInInjectionContext(() =>
    pageDataResolver({} as ActivatedRouteSnapshot, { url } as RouterStateSnapshot),
  ) as Promise<PageDataDocument>;
}

/** Whether a promise settles, either way, before a few turns of the event loop have passed. */
async function settledWithin(promise: Promise<unknown>): Promise<boolean> {
  let settled = false;
  promise.then(
    () => (settled = true),
    () => (settled = true),
  );
  for (let turn = 0; turn < 5; turn++) {
    await Promise.resolve();
  }
  return settled;
}

describe('pageDataResolver on the server', () => {
  let source: CountingSource;

  function configure(answer: PageDataDocument | null) {
    source = new CountingSource(answer);
    TestBed.configureTestingModule({
      providers: [
        { provide: PLATFORM_ID, useValue: 'server' },
        { provide: PageDataSource, useValue: source },
      ],
    });
  }

  it('loads the path once, without its query or fragment, and leaves the data for the browser', async () => {
    configure(PAGE);
    expect(await resolve('/?utm=1#top')).toBe(PAGE);
    expect(source.paths).toEqual(['/']);
    expect(TestBed.inject(TransferState).get(PAGE_DATA_KEY, null)).toEqual({
      path: '/',
      data: forBrowser(PAGE),
    });
  });

  it('refuses to render a path the site has no page for', async () => {
    configure(null);
    await expect(resolve('/missing')).rejects.toThrow('No page data for /missing.');
    expect(TestBed.inject(TransferState).hasKey(PAGE_DATA_KEY)).toBe(false);
  });
});

describe('pageDataResolver in the browser', () => {
  let source: CountingSource;

  beforeEach(() => {
    source = new CountingSource(PAGE);
    TestBed.configureTestingModule({
      providers: [
        { provide: PLATFORM_ID, useValue: 'browser' },
        { provide: PageDataSource, useValue: source },
      ],
    });
  });

  it('reads what the server rendered with and never fetches', async () => {
    TestBed.inject(TransferState).set(PAGE_DATA_KEY, { path: '/', data: PAGE });
    expect(await resolve('/')).toEqual(PAGE);
    expect(source.paths).toEqual([]);
  });

  // A failed navigation would let hydration clear the server's page (e2e-site proves it), so the navigation is left
  // unfinished and the reason logged.
  it('leaves the navigation unfinished rather than fetch when the page brought no data', async () => {
    const logged = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    expect(await settledWithin(resolve('/'))).toBe(false);
    expect(logged).toHaveBeenCalledWith(expect.stringMatching(/never fetches/));
    expect(source.paths).toEqual([]);
    logged.mockRestore();
  });

  it('never hands one path the data another path was rendered with', async () => {
    const logged = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    TestBed.inject(TransferState).set(PAGE_DATA_KEY, { path: '/', data: PAGE });
    expect(await settledWithin(resolve('/elsewhere'))).toBe(false);
    expect(logged).toHaveBeenCalledOnce();
    expect(source.paths).toEqual([]);
    logged.mockRestore();
  });
});

describe('FakePageDataSource', () => {
  it("has the contract's post example at the root and nothing elsewhere", async () => {
    const fake = new FakePageDataSource();
    expect((await fake.load('/'))?.page.kind).toBe('post');
    expect((await fake.load('/lemon-tart'))?.page.kind).toBe('post');
    expect(await fake.load('/other')).toBeNull();
  });
});

// PP7.6, PP7.7, PP7.8: the body's HTML and all of a card but its controls render inside `hydrate never`, so the browser
// is handed neither again - only each part's place and kind, and what the controls wake into.
describe('what the browser is handed', () => {
  const post = pageDataExamples.post as PageDataDocument;

  it("is the post less its body's HTML and the card's static parts, each kept in its place", () => {
    const handed = forBrowser(post);
    if (handed.page.kind !== 'post' || post.page.kind !== 'post') {
      throw new Error('the example is a post');
    }
    expect(handed.page.body.map((segment) => segment.kind)).toEqual(
      post.page.body.map((segment) => segment.kind),
    );
    for (const segment of handed.page.body) {
      if (segment.kind === 'html') {
        expect(segment.html).toBe('');
      }
    }
    // PP7.8: the card hands over what its controls wake into - every size in every unit system, the steps, the times
    // whose yield changes with the size, and the anchor their labels are named under - and nothing else.
    const original = post.page.body.find((segment) => segment.kind === 'recipe-card')!.card;
    const card = handed.page.body.find((segment) => segment.kind === 'recipe-card')!.card;
    expect(card).toEqual({
      anchor: original.anchor,
      times: original.times,
      offersServings: original.offersServings,
      defaultVariant: original.defaultVariant,
      variants: original.variants,
      steps: original.steps,
      printHref: '',
      title: '',
      summary: null,
      image: null,
      author: null,
      equipment: [],
      notes: [],
      courses: [],
      cuisines: [],
      diets: [],
      allergens: [],
      nutrition: null,
      video: null,
    });
    // What the card shows around its controls renders on the server and is never read again in the browser.
    for (const words of [
      'Keeps three days',
      '9-inch tart pan',
      'Bright and silky',
      '1 slice',
      'Vegetarian',
    ]) {
      expect(JSON.stringify(handed), words).not.toContain(words);
    }
    expect(handed.site).toEqual(post.site);
    expect(handed.schemaVersion).toBe(post.schemaVersion);
    expect(JSON.stringify(handed)).not.toContain('crisp, buttery shell');
  });

  it('keeps of the head only the title the frame writes again', () => {
    const handed = forBrowser(post);
    expect(handed.page.head).toEqual({
      title: post.page.head.title,
      description: null,
      canonicalUrl: null,
      robots: post.page.head.robots,
      openGraph: null,
      jsonLd: null,
    });
  });

  it('leaves out the top of the post, which never hydrates', () => {
    const handed = forBrowser(post);
    if (handed.page.kind !== 'post') {
      throw new Error('the example is a post');
    }
    expect(handed.page).toMatchObject({
      kind: 'post',
      title: 'Lemon tart',
      breadcrumbs: [],
      excerpt: null,
      byline: null,
      updated: null,
      featuredImage: null,
      categories: [],
      tags: [],
      jumpToRecipe: null,
    });
    expect(JSON.stringify(handed)).not.toContain('How to make a sharp, silky lemon tart.');
    // The sizes the controls switch between are the card's largest piece and stay (PP7.8); what is saved is the rest
    // of the post and the rest of the card.
    expect(JSON.stringify(handed).length).toBeLessThan(JSON.stringify(post).length - 2_500);
  });

  it('is every kind with nothing to wake as it is', () => {
    for (const document of Object.values(pageDataExamples) as PageDataDocument[]) {
      if (document.page.kind !== 'post' && document.page.kind !== 'print') {
        expect(forBrowser(document), document.page.kind).toBe(document);
      }
    }
  });

  // PP7.9: a recipe's print page wakes nothing at all - its card renders inside `hydrate never` - so the browser is
  // handed none of it, not even the sizes a post's controls would switch between.
  it('hands a print page the way back to the post, and nothing of its card', () => {
    const print = pageDataExamples.print as PageDataDocument;
    const handed = forBrowser(print);
    if (handed.page.kind !== 'print' || print.page.kind !== 'print') {
      throw new Error('the example is a print page');
    }
    expect(handed.page.postTitle).toBe(print.page.postTitle);
    expect(handed.page.postUrl).toBe(print.page.postUrl);
    expect(handed.page.card).toEqual({
      ...cardForBrowser(print.page.card, false),
      anchor: print.page.card.anchor,
    });
    expect(handed.page.card.variants).toEqual([]);
    expect(handed.page.card.steps).toEqual([]);
    for (const words of ['plums', 'crumble topping', 'Bake until']) {
      expect(JSON.stringify(handed), words).not.toContain(words);
    }
    expect(JSON.stringify(handed).length).toBeLessThan(JSON.stringify(print).length - 2_000);
    // The page data the server renders with is never changed.
    expect(print.page.card.variants.length).toBeGreaterThan(0);
  });

  it('leaves the page data the server renders with as it was', () => {
    const before = JSON.stringify(post);
    forBrowser(post);
    expect(JSON.stringify(post)).toBe(before);
  });
});
