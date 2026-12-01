import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ApplicationRef } from '@angular/core';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import axe from 'axe-core';
import { ApiResult } from '../../core/api/api-problem';
import { AccountProfile, ProfileClient } from '../../core/session/profile-client';
import { unsavedNameGuard } from './unsaved-name-guard';
import { YourName } from './your-name';

@Component({ selector: 'ppa-sign-in-stand-in', template: '<h1>Sign in</h1>' })
class SignInStandIn {}

@Component({ selector: 'ppa-elsewhere-stand-in', template: '<h1>Your sites</h1>' })
class ElsewhereStandIn {}

const EMAIL = 'cook@example.test';

/** jsdom has no `showModal()`: opened and closed as a browser does, for these specs only. */
function installDialogStandIn(): () => void {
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
  return () => {
    proto['showModal'] = had.showModal;
    proto['close'] = had.close;
  };
}

function ok(displayName: string | null): ApiResult<AccountProfile> {
  return { ok: true, status: 200, value: { displayName } };
}

function refused(
  status: number,
  code: string,
  title: string,
  errors?: Readonly<Record<string, readonly string[]>>,
): ApiResult<AccountProfile> {
  return {
    ok: false,
    problem: { status, code, title, ...(errors === undefined ? {} : { errors }) },
  };
}

/** Answers from a queue a test fills; an empty queue answers the name the fake holds. */
class FakeProfiles {
  readonly reads: number[] = [];
  readonly writes: (string | null)[] = [];
  held: string | null = null;
  readonly getQueue: (ApiResult<AccountProfile> | 'never')[] = [];
  readonly setQueue: (ApiResult<AccountProfile> | 'never')[] = [];

  get(): Promise<ApiResult<AccountProfile>> {
    this.reads.push(this.reads.length);
    return this.take(this.getQueue, () => ok(this.held));
  }

  set(displayName: string | null): Promise<ApiResult<AccountProfile>> {
    this.writes.push(displayName);
    return this.take(this.setQueue, () => {
      this.held = displayName;
      return ok(displayName);
    });
  }

  private take(
    queue: (ApiResult<AccountProfile> | 'never')[],
    fallback: () => ApiResult<AccountProfile>,
  ): Promise<ApiResult<AccountProfile>> {
    const next = queue.shift();
    if (next === 'never') {
      return new Promise<ApiResult<AccountProfile>>(() => undefined);
    }
    return Promise.resolve(next ?? fallback());
  }
}

async function open(prepare: (profiles: FakeProfiles) => void = () => undefined) {
  const profiles = new FakeProfiles();
  prepare(profiles);
  TestBed.configureTestingModule({
    providers: [
      { provide: ProfileClient, useValue: profiles },
      provideRouter([
        { path: 'sign-in', component: SignInStandIn },
        { path: 'dashboard', pathMatch: 'full', component: ElsewhereStandIn },
        {
          path: 'dashboard/account',
          component: YourName,
          canDeactivate: [unsavedNameGuard],
        },
      ]),
    ],
  });
  const harness = await RouterTestingHarness.create();
  const settle = async () => {
    for (let i = 0; i < 3; i += 1) {
      await harness.fixture.whenStable();
      harness.fixture.detectChanges();
    }
  };
  // While a navigation waits on this screen's answer, the app is never stable, so rendering is driven by hand.
  const appRef = TestBed.inject(ApplicationRef);
  const tick = async () => {
    for (let i = 0; i < 5; i += 1) {
      await new Promise((resolve) => setTimeout(resolve, 0));
      appRef.tick();
    }
  };
  const router = TestBed.inject(Router);
  await router.navigateByUrl('/dashboard/account');
  await settle();
  const root = () => harness.fixture.nativeElement as HTMLElement;
  const text = () => root().textContent?.replace(/\s+/g, ' ').trim() ?? '';
  const box = () => root().querySelector<HTMLInputElement>('input[data-field="displayName"]');
  return {
    profiles,
    root,
    text,
    box,
    settle,
    tick,
    url: () => router.url,
    h1: () => [...root().querySelectorAll('h1')].map((h) => h.textContent?.trim()),
    notices: () =>
      [...root().querySelectorAll('pp-notice')].map((notice) =>
        notice.textContent?.replace(/\s+/g, ' ').trim(),
      ),
    undoButton: () =>
      [...root().querySelectorAll<HTMLButtonElement>('button')].find(
        (candidate) => candidate.textContent?.trim() === 'Undo changes',
      ) ?? null,
    fieldError: () =>
      root().querySelector('pp-field [data-message="error"], pp-field .error')?.textContent?.trim(),
    type: async (value: string) => {
      const input = box();
      if (!input) {
        throw new Error('The name box is not on the screen.');
      }
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await settle();
    },
    // jsdom has no `requestSubmit`, so a press on Save is the submit it would make in a browser; the Playwright
    // flow presses the button itself.
    save: async () => {
      root().querySelector('form')?.dispatchEvent(new Event('submit'));
      await settle();
    },
    press: async (name: string, whileLeaving = false) => {
      const match = [...root().querySelectorAll<HTMLButtonElement>('button')].find(
        (candidate) =>
          (candidate.getAttribute('aria-label') ?? candidate.textContent?.trim()) === name,
      );
      if (!match) {
        throw new Error(`No button named '${name}'.`);
      }
      match.click();
      await (whileLeaving ? tick() : settle());
    },
    /** Starts a move away from this screen; the promise answers once the guard has, so a test awaits it last. */
    leave: () => router.navigateByUrl('/dashboard').then(async (left) => (await settle(), left)),
    dialog: () => root().querySelector('pp-dialog dialog[open]'),
  };
}

type Page = Awaited<ReturnType<typeof open>>;

async function violations(page: Page): Promise<string[]> {
  const results = await axe.run(page.root(), {
    runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'] },
    rules: { 'color-contrast': { enabled: false } },
  });
  return results.violations.map(
    (violation) =>
      `${violation.id}: ${violation.nodes.map((node) => node.target.join(' ')).join(', ')}`,
  );
}

describe('Your name (PP5.19b)', () => {
  let removeDialogStandIn: () => void;

  beforeEach(() => {
    removeDialogStandIn = installDialogStandIn();
  });

  afterEach(() => removeDialogStandIn());

  it('reads the name the account holds into the box, under the one heading', async () => {
    const page = await open((profiles) => (profiles.held = "  Robin  O'Nuñez 🍋 "));

    expect(page.h1()).toEqual(['Your name']);
    expect(page.box()?.value).toBe("  Robin  O'Nuñez 🍋 ");
    expect(page.profiles.reads).toHaveLength(1);
    expect(page.profiles.writes).toEqual([]);
  });

  // The restriction: where the name shows is said on the screen, before anything is saved.
  it('says where the name shows before it is saved', async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));

    expect(page.text()).toContain('This is the name on the posts you write');
    expect(page.text()).toContain('on every blog you write for');
    expect(page.text()).toContain('posts you have already published');
  });

  // The restriction: never an address as a name. Nothing on the screen offers one, and nothing fills the box.
  it('offers no address as a name and leaves the box empty when there is none', async () => {
    const page = await open();

    expect(page.box()?.value).toBe('');
    expect(page.box()?.getAttribute('placeholder')).toBeNull();
    expect(page.text()).not.toContain(EMAIL);
    expect(page.text()).not.toContain('@');
    expect(page.text()).toContain("You don't have a name yet");
  });

  it('saves the name exactly as it was typed and says so', async () => {
    const page = await open();

    await page.type('  Robin  Baker ');
    await page.save();

    expect(page.profiles.writes).toEqual(['  Robin  Baker ']);
    expect(page.notices().join(' ')).toContain('Your name is saved.');
    expect(page.box()?.value).toBe('  Robin  Baker ');
    // Saved, so leaving asks nothing.
    expect(await page.leave()).toBe(true);
  });

  it('keeps words typed while the save was on its way, and sends them next', async () => {
    const page = await open();
    page.profiles.setQueue.push('never');

    await page.type('Robin');
    await page.save();
    // The answer is still out; the person carries on typing.
    await page.type('Robin Baker');
    page.profiles.setQueue.length = 0;
    await page.settle();

    expect(page.box()?.value).toBe('Robin Baker');
  });

  it('empties the box to go back to having no name', async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));

    await page.type('');
    await page.save();

    expect(page.profiles.writes).toEqual([null]);
    expect(page.notices().join(' ')).toContain('Your name has been removed.');
    expect(page.text()).toContain("You don't have a name yet");
  });

  it('sends nothing when the name has not changed, and says so without claiming what the account holds now', async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));

    await page.save();

    expect(page.profiles.writes).toEqual([]);
    expect(page.notices().join(' ')).toContain('There is no change to save.');
  });

  it('sends nothing for an empty box on an account that has no name', async () => {
    const page = await open();

    await page.save();

    expect(page.profiles.writes).toEqual([]);
    expect(page.notices().join(' ')).toContain("There's no name here to remove.");
  });

  it("shows the API's words under the box for a name it will not keep, and keeps what was typed", async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));
    page.profiles.setQueue.push(
      refused(400, 'validation-failed', 'Check the details and try again.', {
        displayName: ['Take out the line breaks and hidden characters.'],
      }),
    );

    await page.type('Robin\u0007Baker');
    await page.save();

    expect(page.text()).toContain('Take out the line breaks and hidden characters.');
    expect(page.box()?.value).toBe('Robin\u0007Baker');
    expect(document.activeElement).toBe(page.box());
    // A refusal is not shown twice: the field has the words, so no notice repeats them.
    expect(page.notices()).toEqual([]);
  });

  it('sends the same name again when the account changed in that moment, and shows a second refusal', async () => {
    const page = await open();
    page.profiles.setQueue.push(
      refused(409, 'changed-elsewhere', 'Your account changed just now. Try again.'),
    );

    await page.type('Robin Baker');
    await page.save();

    expect(page.profiles.writes).toEqual(['Robin Baker', 'Robin Baker']);
    expect(page.notices().join(' ')).toContain('Your name is saved.');

    page.profiles.setQueue.push(
      refused(409, 'changed-elsewhere', 'Your account changed just now. Try again.'),
      refused(409, 'changed-elsewhere', 'Your account changed just now. Try again.'),
    );
    await page.type('Sam Crumb');
    await page.save();

    expect(page.profiles.writes).toHaveLength(4);
    expect(page.notices().join(' ')).toContain('Your account changed just now. Try again.');
    expect(page.box()?.value).toBe('Sam Crumb');
  });

  it('keeps the typed name when the save cannot be sent at all', async () => {
    const page = await open();
    page.profiles.setQueue.push(
      refused(
        0,
        'unreachable',
        "We couldn't reach PantryPress. Check your connection and try again.",
      ),
    );

    await page.type('Robin Baker');
    await page.save();

    expect(page.notices().join(' ')).toContain("We couldn't reach PantryPress");
    expect(page.box()?.value).toBe('Robin Baker');
  });

  it('sends a caller whose session has ended to sign in, with the way back', async () => {
    const page = await open();
    page.profiles.setQueue.push(refused(401, 'session-ended', 'Your session has ended.'));

    await page.type('Robin Baker');
    await page.save();

    expect(page.url()).toBe('/sign-in?next=%2Fdashboard%2Faccount&reason=signed-out');
    // The way to sign in is never blocked by a question about a name no session can save.
    expect(page.dialog()).toBeNull();
  });

  it('sends the caller to sign in when a save finds the account gone', async () => {
    const page = await open((profiles) =>
      profiles.setQueue.push(refused(404, 'account-not-found', "We couldn't find that account.")),
    );

    await page.type('Robin Baker');
    await page.save();

    expect(page.url()).toBe('/sign-in?next=%2Fdashboard%2Faccount&reason=unavailable');
    expect(page.dialog()).toBeNull();
  });

  it('sends the caller to sign in when the read finds the account gone', async () => {
    // Not "We couldn't read your name" with a Try again that could never work.
    const page = await open((profiles) =>
      profiles.getQueue.push(refused(404, 'account-not-found', "We couldn't find that account.")),
    );

    expect(page.url()).toBe('/sign-in?next=%2Fdashboard%2Faccount&reason=unavailable');
    expect(page.text()).not.toContain("We couldn't read your name");
  });

  it('says when the name could not be read, and tries again when asked', async () => {
    const page = await open((profiles) =>
      profiles.getQueue.push(refused(503, 'unexpected-error', 'Something went wrong on our side.')),
    );

    expect(page.text()).toContain("We couldn't read your name");
    expect(page.box()).toBeNull();

    page.profiles.held = 'Robin Baker';
    await page.press('Try again');

    expect(page.profiles.reads).toHaveLength(2);
    expect(page.box()?.value).toBe('Robin Baker');
  });

  it('takes a change back with Undo, and offers it only while there is one', async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));
    expect(page.undoButton()).toBeNull();

    await page.type('Sam Crumb');
    expect(page.undoButton()).not.toBeNull();
    await page.press('Undo changes');

    expect(page.box()?.value).toBe('Robin Baker');
    expect(page.profiles.writes).toEqual([]);
    expect(page.undoButton()).toBeNull();
    // Saved again, so leaving asks nothing.
    expect(await page.leave()).toBe(true);
  });

  it('takes "saved" off the screen as soon as the name is typed over', async () => {
    const page = await open();

    await page.type('Robin Baker');
    await page.save();
    expect(page.notices().join(' ')).toContain('Your name is saved.');

    await page.type('Robin B');

    // "Your name is saved." must never sit over a name that is not.
    expect(page.notices().join(' ')).not.toContain('Your name is saved.');
  });

  // The one thing a leave question must not hide: which name the posts would keep.
  it('names the saved name in the question', async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));
    await page.type('Sam Crumb');

    const leaving = page.leave();
    await page.tick();

    expect(page.text()).toContain('your posts keep the name they have: Robin Baker.');
    await page.press('Stay on this page', true);
    expect(await leaving).toBe(false);
  });

  it('says in the question when there is no name to keep', async () => {
    const page = await open();
    await page.type('Sam Crumb');

    const leaving = page.leave();
    await page.tick();

    expect(page.text()).toContain('your posts carry on showing no name');
    await page.press('Stay on this page', true);
    expect(await leaving).toBe(false);
  });

  it('asks the browser before a reload drops a name that is not saved', async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));
    const asked = () => {
      const event = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(event);
      return event.defaultPrevented;
    };

    expect(asked()).toBe(false);

    await page.type('Sam Crumb');
    expect(asked()).toBe(true);

    await page.save();
    expect(asked()).toBe(false);
  });

  it('asks before leaving with a name that is not saved, and staying is the answer', async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));
    await page.type('Robin B');

    const leaving = page.leave();
    await page.tick();
    expect(page.dialog()).not.toBeNull();
    expect(page.text()).toContain("Your name isn't saved yet");

    await page.press('Stay on this page', true);
    expect(await leaving).toBe(false);
    expect(page.url()).toBe('/dashboard/account');
    expect(page.box()?.value).toBe('Robin B');
    expect(page.profiles.writes).toEqual([]);
  });

  it('leaves when asked to, keeping the name the account has', async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));
    await page.type('Robin B');

    const leaving = page.leave();
    await page.tick();
    await page.press('Leave anyway', true);

    expect(await leaving).toBe(true);
    expect(page.url()).toBe('/dashboard');
    expect(page.profiles.writes).toEqual([]);
  });

  it('has no accessibility violations, reading, refused, or asking to leave', async () => {
    const page = await open((profiles) => (profiles.held = 'Robin Baker'));
    expect(await violations(page)).toEqual([]);

    page.profiles.setQueue.push(
      refused(400, 'validation-failed', 'Check the details and try again.', {
        displayName: ['Type your name, or leave it out.'],
      }),
    );
    await page.type(' ');
    await page.save();
    expect(await violations(page)).toEqual([]);

    const leaving = page.leave();
    await page.tick();
    expect(await violations(page)).toEqual([]);
    await page.press('Stay on this page', true);
    expect(await leaving).toBe(false);
  });
});
