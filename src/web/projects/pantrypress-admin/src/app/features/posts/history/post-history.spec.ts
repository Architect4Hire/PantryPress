import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import axe from 'axe-core';
import type { ApiProblem, ApiResult } from '../../../core/api/api-problem';
import {
  type PostRevisionComparison,
  type PostRevisionPage,
  PostsClient,
} from '../../../core/posts/posts-client';
import { PostHistory, type VersionChoice } from './post-history';

const AT = new Date().toISOString();

const page = (numbers: number[], nextCursor: string | null = null): PostRevisionPage => ({
  items: numbers.map((number) => ({ id: `r${number}`, number, kind: 'draft', at: AT })),
  nextCursor,
});

const paragraph = (text: string) => ({
  type: 'paragraph' as const,
  content: [{ type: 'text' as const, text }] as [{ type: 'text'; text: string }],
});

const COMPARED: PostRevisionComparison = {
  from: { revision: 'r3', number: 3, at: AT },
  to: { revision: null, number: null, at: AT },
  fields: [
    { field: 'title', from: 'Apple pie', to: 'Apple tart', changed: true },
    { field: 'slug', from: 'apple-pie', to: 'apple-tart', changed: true },
    { field: 'excerpt', from: null, to: null, changed: false },
  ],
  blocks: [
    { kind: 'unchanged', block: paragraph('Preheat the oven.'), fromIndex: 0, toIndex: 0 },
    { kind: 'unchanged', block: paragraph('Roll the dough.'), fromIndex: 1, toIndex: 1 },
    { kind: 'removed', block: paragraph('Bake for an hour.'), fromIndex: 2, toIndex: null },
    { kind: 'added', block: paragraph('Bake for fifty minutes.'), fromIndex: null, toIndex: 2 },
    { kind: 'added', block: { type: 'horizontalRule' }, fromIndex: null, toIndex: 3 },
  ],
};

const SAME: PostRevisionComparison = {
  ...COMPARED,
  fields: COMPARED.fields.map((field) => ({ ...field, changed: field.field === 'slug' })),
  blocks: [COMPARED.blocks[0]],
};

const problem = (status: number, code: string): ApiProblem => ({ status, code, title: `${code}.` });

class FakePosts {
  readonly asked: { kind: string; cursor?: string; from?: string | null }[] = [];
  histories: ApiResult<PostRevisionPage>[] = [];
  comparisons: ApiResult<PostRevisionComparison>[] = [];
  history = (_slug: string, _id: string, cursor?: string) => {
    this.asked.push({ kind: 'history', cursor });
    return Promise.resolve(
      this.histories.shift() ?? { ok: true as const, status: 200, value: page([]) },
    );
  };
  compare = (_slug: string, _id: string, from: string | null) => {
    this.asked.push({ kind: 'compare', from });
    return Promise.resolve(
      this.comparisons.shift() ?? { ok: true as const, status: 200, value: COMPARED },
    );
  };
}

@Component({
  imports: [PostHistory],
  template: `<main>
    <ppa-post-history
      siteSlug="apple-pie"
      postId="p1"
      (selection)="selections.push($event)"
      (signedOut)="signedOut.push($event)"
    />
  </main>`,
})
class Host {
  readonly selections: (VersionChoice | null)[] = [];
  readonly signedOut: ApiProblem[] = [];
}

async function render(prepare: (posts: FakePosts) => void = () => undefined) {
  const posts = new FakePosts();
  prepare(posts);
  TestBed.configureTestingModule({ providers: [{ provide: PostsClient, useValue: posts }] });
  const fixture = TestBed.createComponent(Host);
  const settle = async () => {
    for (let i = 0; i < 4; i += 1) {
      fixture.detectChanges();
      await fixture.whenStable();
    }
  };
  await settle();
  const root = fixture.nativeElement as HTMLElement;
  const text = () => root.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  const button = (name: string) => {
    const match = [...root.querySelectorAll<HTMLButtonElement>('button')].find((b) =>
      b.textContent?.replace(/\s+/g, ' ').trim().startsWith(name),
    );
    if (!match) {
      throw new Error(`No button named '${name}'.`);
    }
    return match;
  };
  const press = async (name: string) => {
    button(name).click();
    await settle();
  };
  return { posts, fixture, host: fixture.componentInstance, root, text, button, press, settle };
}

describe('post history (PP5.12, POST-003)', () => {
  it('lists the kept versions newest first, each a button naming it and when it was kept', async () => {
    const view = await render((posts) =>
      posts.histories.push({ ok: true, status: 200, value: page([4, 3]) }),
    );

    // Each is a button whose name is the version and its time: two inline-flex parts, spoken apart.
    const versions = [...view.root.querySelectorAll('.version')].map((b) => [
      b.querySelector('.version-name')?.textContent?.trim(),
      b.querySelector('.version-when')?.textContent?.trim(),
    ]);
    expect(versions).toEqual([
      ['Version 4', expect.stringMatching(/^Today at /)],
      ['Version 3', expect.stringMatching(/^Today at /)],
    ]);
    expect(view.text()).toContain('A version is kept as you write, every few minutes.');
  });

  it('says when there are no earlier versions yet', async () => {
    const view = await render();

    expect(view.text()).toContain('No versions yet.');
  });

  it('says when the list could not be loaded, and loads it again on request', async () => {
    const view = await render((posts) =>
      posts.histories.push({ ok: false, problem: problem(500, 'unexpected-error') }),
    );
    expect(view.text()).toContain("The versions couldn't be loaded");

    view.posts.histories.push({ ok: true, status: 200, value: page([1]) });
    await view.press('Try again');

    expect(view.text()).toContain('Version 1');
  });

  it('shows older versions a page at a time, and says when they could not be loaded', async () => {
    const view = await render((posts) => {
      posts.histories.push({ ok: true, status: 200, value: page([3, 2], 'c1') });
      posts.histories.push({ ok: false, problem: problem(0, 'unreachable') });
      posts.histories.push({ ok: true, status: 200, value: page([2, 1]) });
    });

    await view.press('Show older versions');
    expect(view.text()).toContain("Older versions couldn't be loaded.");

    await view.press('Try again');

    expect(view.posts.asked.filter((a) => a.kind === 'history').map((a) => a.cursor)).toEqual([
      undefined,
      'c1',
      'c1',
    ]);
    // A version already listed is never listed twice.
    expect(view.root.querySelectorAll('.version')).toHaveLength(3);
    expect(view.text()).not.toContain('Show older versions');
  });

  it('compares a chosen version with the post as it is now, field by field and block by block', async () => {
    const view = await render((posts) =>
      posts.histories.push({ ok: true, status: 200, value: page([3]) }),
    );

    await view.press('Version 3');

    expect(view.posts.asked.at(-1)).toEqual({ kind: 'compare', from: 'r3' });
    const heading = view.root.querySelector('#history-compare-heading') as HTMLElement;
    expect(heading.textContent).toMatch(/Version 3, Today at /);
    expect(document.activeElement).toBe(heading);

    // Only the fields that differ, both values, and a word about the address.
    const fields = view.root.querySelector('.fields')?.textContent?.replace(/\s+/g, ' ');
    expect(fields).toContain('Title: This version: Apple pieNow: Apple tart');
    expect(fields).toContain('Using this version keeps the web address the post has now.');
    expect(fields).not.toContain('Excerpt');

    // The edited block is one change; the new divider stands alone; the unchanged run folds.
    const rows = [...view.root.querySelectorAll('.row')].map((row) =>
      row.getAttribute('data-kind'),
    );
    expect(rows).toEqual(['unchanged', 'changed', 'added']);
    expect(view.text()).toContain('2 parts unchanged');
    const changed = view.root
      .querySelector('[data-kind="changed"]')
      ?.textContent?.replace(/\s+/g, ' ');
    expect(changed).toContain('This version: Bake for an hour.Now: Bake for fifty minutes.');
    expect(view.root.querySelector('[data-kind="added"]')?.textContent).toContain('Goes');
    expect(view.root.querySelector('[data-kind="changed"]')?.textContent).toContain('Changes');
  });

  it('tells the screen which version is open once it is compared, and when none is', async () => {
    const view = await render((posts) =>
      posts.histories.push({ ok: true, status: 200, value: page([3]) }),
    );
    await view.press('Version 3');

    expect(view.host.selections.at(-1)).toEqual({
      id: 'r3',
      number: 3,
      when: expect.stringMatching(/^Today at /),
      same: false,
    });

    await view.press('All versions');
    expect(view.host.selections.at(-1)).toBeNull();
  });

  it('says when the version says what the post says now, and tells the screen so', async () => {
    const view = await render((posts) => {
      posts.histories.push({ ok: true, status: 200, value: page([3]) });
      posts.comparisons.push({ ok: true, status: 200, value: SAME });
    });
    await view.press('Version 3');

    expect(view.text()).toContain('This version says what your post says now');
    expect(view.host.selections.at(-1)).toEqual(expect.objectContaining({ same: true }));
  });

  it('names a block that changed kind, and a change of formatting alone, in words', async () => {
    const view = await render((posts) => {
      posts.histories.push({ ok: true, status: 200, value: page([3]) });
      posts.comparisons.push({
        ok: true,
        status: 200,
        value: {
          ...COMPARED,
          fields: [],
          blocks: [
            { kind: 'removed', block: paragraph('Method'), fromIndex: 0, toIndex: null },
            {
              kind: 'added',
              block: {
                type: 'heading',
                attrs: { level: 2 },
                content: [{ type: 'text', text: 'Method' }],
              },
              fromIndex: null,
              toIndex: 0,
            },
            { kind: 'removed', block: paragraph('Zest first.'), fromIndex: 1, toIndex: null },
            {
              kind: 'added',
              block: {
                type: 'paragraph',
                content: [{ type: 'text', marks: [{ type: 'bold' }], text: 'Zest first.' }],
              },
              fromIndex: null,
              toIndex: 1,
            },
          ],
        },
      });
    });
    await view.press('Version 3');

    const rows = [...view.root.querySelectorAll('[data-kind="changed"]')].map((row) =>
      row.textContent?.replace(/\s+/g, ' '),
    );
    expect(rows[0]).toContain('Paragraph, now a heading');
    expect(rows[0]).not.toContain('Only the bold');
    expect(rows[1]).toContain('Only the bold, italic, or links differ.');
  });

  it('ignores a comparison that arrives after another version was chosen', async () => {
    let land: (value: ApiResult<PostRevisionComparison>) => void = () => undefined;
    const view = await render((posts) => {
      posts.histories.push({ ok: true, status: 200, value: page([3, 2]) });
    });
    view.posts.compare = (_slug: string, _id: string, from: string | null) => {
      view.posts.asked.push({ kind: 'compare', from });
      return from === 'r3'
        ? new Promise((resolve) => (land = resolve))
        : Promise.resolve({ ok: true as const, status: 200, value: SAME });
    };
    await view.press('Version 3');
    await view.press('All versions');
    await view.press('Version 2');

    land({ ok: true, status: 200, value: COMPARED });
    await view.settle();

    expect(view.root.querySelector('#history-compare-heading')?.textContent).toContain('Version 2');
    expect(view.text()).toContain('This version says what your post says now');
    expect(view.host.selections.at(-1)).toEqual(expect.objectContaining({ id: 'r2' }));
  });

  it('moves focus to the first version an older page brought', async () => {
    const view = await render((posts) => {
      posts.histories.push({ ok: true, status: 200, value: page([3], 'c1') });
      posts.histories.push({ ok: true, status: 200, value: page([2, 1]) });
    });

    await view.press('Show older versions');

    expect(document.activeElement?.getAttribute('data-version')).toBe('r2');
  });

  it('says the post is gone when a comparison finds it so, with focus on the list', async () => {
    const view = await render((posts) => {
      posts.histories.push({ ok: true, status: 200, value: page([3]) });
      posts.comparisons.push({ ok: false, problem: problem(404, 'post-not-found') });
    });
    await view.press('Version 3');

    expect(view.text()).toContain('This post is no longer on this site.');
    expect(document.activeElement?.id).toBe('history-list-heading');
    expect(view.host.selections.at(-1)).toBeNull();
  });

  it('says to wait when comparisons are asked for too often, and compares again on request', async () => {
    const view = await render((posts) => {
      posts.histories.push({ ok: true, status: 200, value: page([3]) });
      posts.comparisons.push({ ok: false, problem: problem(429, 'too-many-requests') });
    });
    await view.press('Version 3');
    expect(view.text()).toContain('Too many comparisons at once. Wait a minute, then try again.');

    await view.press('Try again');

    expect(view.root.querySelectorAll('.row').length).toBeGreaterThan(0);
  });

  it('says when a version cannot be found, and goes back to the list with focus on it', async () => {
    const view = await render((posts) => {
      posts.histories.push({ ok: true, status: 200, value: page([3]) });
      posts.comparisons.push({ ok: false, problem: problem(404, 'post-revision-not-found') });
    });
    await view.press('Version 3');
    expect(view.text()).toContain("This version couldn't be found.");

    await view.press('All versions');

    expect(document.activeElement?.getAttribute('data-version')).toBe('r3');
  });

  it('says the post is gone when it is no longer on the site', async () => {
    const view = await render((posts) =>
      posts.histories.push({ ok: false, problem: problem(404, 'post-not-found') }),
    );

    expect(view.text()).toContain('This post is no longer on this site.');
  });

  it('hands a session that ended to the screen', async () => {
    const view = await render((posts) =>
      posts.histories.push({ ok: false, problem: problem(401, 'session-ended') }),
    );

    expect(view.host.signedOut.map((p) => p.code)).toEqual(['session-ended']);
  });

  it('passes axe on the list and on a comparison (contrast is the browser run’s)', async () => {
    const view = await render((posts) =>
      posts.histories.push({ ok: true, status: 200, value: page([3, 2]) }),
    );
    const check = async () => {
      const results = await axe.run(view.root, {
        runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
        rules: { 'color-contrast': { enabled: false } },
      });
      return results.violations.map(
        (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`,
      );
    };

    expect(await check()).toEqual([]);
    await view.press('Version 3');
    expect(await check()).toEqual([]);
  });
});
