import { PLATFORM_ID, TransferState } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';
import { FakePageDataSource } from './fake-page-data-source';
import { PageDataDocument } from './generated/page-data';
import { pageDataExamples } from './generated/page-data.examples';
import { PageDataSource } from './page-data';
import { PAGE_DATA_KEY, pageDataResolver } from './page-data.resolver';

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
      data: PAGE,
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
