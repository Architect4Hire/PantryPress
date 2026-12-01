import { DOCUMENT } from '@angular/common';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import {
  PpButton,
  PpCard,
  PpDialog,
  PpField,
  PpNotice,
  PpPageHeader,
  PpProgress,
  PpTextField,
} from '@pantrypress/ui';
import { ApiProblem } from '../../core/api/api-problem';
import { ACCOUNT_PATH } from '../../core/navigation/account-path';
import { CHANGED_ELSEWHERE_CODE } from '../../core/session/account-client';
import { ACCOUNT_NOT_FOUND_CODE, ProfileClient } from '../../core/session/profile-client';
import { signInFor } from '../../core/session/session-guards';
import { feedbackFor, FormFeedback, marksFields, noFeedback } from '../auth/form-feedback';

/** The one field the API names when it refuses a name. */
type NameField = 'displayName';

/**
 * The most characters the API keeps (`DisplayNameRules.MaxLength`). The server's rule is the rule; this only keeps the
 * box from taking more than it would accept, so a long paste is stopped here rather than coming back as a refusal.
 */
const MAX_NAME = 100;

/** What a press came to, said beside the box. */
interface Note {
  readonly tone: 'success' | 'info';
  readonly text: string;
}

/**
 * Your name (PP5.19b, POST-004): the name on everything the signed-in person writes, read and changed here and nowhere
 * else. It is account work, so it sits at `/dashboard/account`, never beside a site: one name serves every blog they
 * write for.
 *
 * - The name is kept exactly as typed (PP5.19a), so nothing here trims, cases, or repairs it; an empty box is no name,
 *   and saving it goes back to having none. Whitespace alone is sent as it stands and meets the API's own words.
 * - Nothing ever offers an email address as a name: the box starts empty, with no placeholder and nothing drawn from
 *   the session.
 * - Saving is a press, not an autosave: a name that saved itself as it was typed would rename the person mid-word on
 *   every post they have written. So a change not saved yet is kept on the screen, leaving asks first, and closing the
 *   tab asks the browser.
 * - `changed-elsewhere` means nothing was written, so the same name is sent once more rather than shown as a failure.
 */
@Component({
  selector: 'ppa-your-name',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PpButton,
    PpCard,
    PpDialog,
    PpField,
    PpNotice,
    PpPageHeader,
    PpProgress,
    PpTextField,
    ReactiveFormsModule,
  ],
  templateUrl: './your-name.html',
  styleUrl: './your-name.css',
})
export class YourName {
  protected readonly maxName = MAX_NAME;
  private readonly profiles = inject(ProfileClient);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly injector = inject(Injector);

  /** Where the screen stands: reading the profile, unable to, or showing it. */
  protected readonly stage = signal<'loading' | 'failed' | 'ready'>('loading');
  /** Why the profile could not be read, in the API's own words. */
  protected readonly loadProblem = signal<ApiProblem | null>(null);
  /** The name the server holds, as last read or saved; null is no name. */
  protected readonly saved = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly feedback = signal<FormFeedback<NameField>>(noFeedback());
  protected readonly note = signal<Note | null>(null);
  /**
   * Set when this screen sends the person somewhere they must go - signing in again - so the leave question never
   * stands in the way of it. A session that has ended cannot save a name, so there is nothing to keep them here for.
   */
  private readonly abandoning = signal(false);
  /** Whether the leave question is open, and the answer it is waiting for. */
  protected readonly leaving = signal(false);
  private answerLeave: ((leave: boolean) => void) | null = null;
  /** Whether a read is on its way, so a second Try again does not start another. */
  private reading = false;

  protected readonly form = new FormGroup({
    displayName: new FormControl('', { nonNullable: true }),
  });
  private readonly name = this.form.controls.displayName;
  private readonly typed = toSignal(this.name.valueChanges, { initialValue: this.name.value });

  /** A name typed and not saved yet. Nothing is unsaved while the profile has not been read. */
  protected readonly unsaved = computed(
    () => !this.abandoning() && this.stage() === 'ready' && this.typed() !== (this.saved() ?? ''),
  );

  constructor() {
    void this.load();
    // A note belongs to the words it was said about: "Your name is saved." must not sit over a name typed since.
    const edits = this.name.valueChanges.subscribe(() => this.note.set(null));
    const view = inject(DOCUMENT).defaultView;
    // Closing the tab or reloading with a name not saved yet: the browser asks, because this screen keeps no draft.
    const unload = (event: BeforeUnloadEvent) => {
      if (untracked(this.unsaved)) {
        event.preventDefault();
      }
    };
    view?.addEventListener('beforeunload', unload);
    inject(DestroyRef).onDestroy(() => {
      edits.unsubscribe();
      view?.removeEventListener('beforeunload', unload);
      this.answerLeave?.(true);
    });
  }

  /** Reads the profile, or says it could not be read, with a way to try again. One read at a time. */
  protected async load(): Promise<void> {
    if (this.reading) {
      return;
    }
    this.reading = true;
    this.stage.set('loading');
    this.loadProblem.set(null);
    this.note.set(null);
    this.feedback.set(noFeedback());
    const result = await this.profiles.get();
    this.reading = false;
    if (result.ok) {
      this.settle(result.value.displayName);
      this.stage.set('ready');
      return;
    }
    if (endsHere(result.problem)) {
      await this.signIn(result.problem);
      return;
    }
    this.loadProblem.set(result.problem);
    this.stage.set('failed');
  }

  protected async save(): Promise<void> {
    if (this.busy() || this.stage() !== 'ready') {
      return;
    }
    // Sent as typed: the API keeps a name exactly as it is given, spaces and all.
    const typed = this.name.value;
    const wanted = typed === '' ? null : typed;
    this.note.set(null);
    this.feedback.set(noFeedback());
    if (wanted === this.saved()) {
      // Nothing to send: the server would save nothing either, and it is kinder to say so than to say "Saved".
      this.note.set({ tone: 'info', text: nothingToSave(wanted) });
      return;
    }

    this.busy.set(true);
    try {
      let result = await this.profiles.set(wanted);
      // The account changed in that same moment, so the name was not written; the same name sent again settles it.
      if (!result.ok && result.problem.code === CHANGED_ELSEWHERE_CODE) {
        result = await this.profiles.set(wanted);
      }
      if (result.ok) {
        // Words typed while the save was on its way are the person's own, so the box is only put right when it still
        // holds what was sent; otherwise the newer words stay, unsaved, and the next press sends them.
        this.saved.set(result.value.displayName);
        if (this.name.value === typed) {
          this.name.setValue(result.value.displayName ?? '');
        }
        this.note.set({ tone: 'success', text: saidSaved(result.value.displayName) });
        return;
      }
      if (endsHere(result.problem)) {
        await this.signIn(result.problem);
        return;
      }
      const feedback = feedbackFor(result.problem, ['displayName']);
      this.feedback.set(feedback);
      if (marksFields(feedback)) {
        afterNextRender(() => this.focusField(), { injector: this.injector });
      }
    } finally {
      this.busy.set(false);
    }
  }

  /** What leaving would mean, with the name the posts would keep, so the question never hides it. */
  protected readonly leaveWords = computed(() => {
    const saved = this.saved();
    return saved === null
      ? "The name you typed hasn't been saved. Leave now and your posts carry on showing no name."
      : `The name you typed hasn't been saved. Leave now and your posts keep the name they have: ${saved}.`;
  });

  /** Puts the box back to the name the account holds, so a change can be taken back without reloading. */
  protected undo(): void {
    if (this.stage() !== 'ready') {
      return;
    }
    this.settle(this.saved());
    this.feedback.set(noFeedback());
    this.note.set({ tone: 'info', text: nothingToSave(this.saved()) });
  }

  /** Leaving with a name not saved yet asks first; staying is the answer a closed question gives. */
  async canLeave(): Promise<boolean> {
    if (!this.unsaved()) {
      return true;
    }
    // A second move while the first is still asking: the router has given up on the first, so it is answered too.
    this.answerLeave?.(false);
    this.leaving.set(true);
    return new Promise((resolve) => (this.answerLeave = resolve));
  }

  protected answer(leave: boolean): void {
    this.leaving.set(false);
    const answer = this.answerLeave;
    this.answerLeave = null;
    answer?.(leave);
  }

  /** The leave question closed by Escape or its close button: stay. */
  protected leaveClosed(open: boolean): void {
    if (!open && this.answerLeave !== null) {
      this.answer(false);
    }
  }

  /** The box shows what the server holds, so nothing is left looking unsaved. For a read, which nobody typed over. */
  private settle(name: string | null): void {
    this.saved.set(name);
    this.name.setValue(name ?? '');
  }

  private async signIn(problem: ApiProblem): Promise<void> {
    this.abandoning.set(true);
    await this.router.navigateByUrl(signInFor(this.router, ACCOUNT_PATH, problem));
  }

  private focusField(): void {
    this.host.querySelector<HTMLInputElement>('input[data-field="displayName"]')?.focus();
  }
}

/**
 * Whether there is nothing left for this screen to do but send the person to sign in again: no session (401), or an
 * account closed as the request ran (`account-not-found`). Either way nothing here can save a name, so "Try again"
 * would never work. Any other 404 - a route that is not there - is left to say it could not be read.
 */
function endsHere(problem: ApiProblem): boolean {
  return problem.status === 401 || problem.code === ACCOUNT_NOT_FOUND_CODE;
}

function saidSaved(name: string | null): string {
  return name === null
    ? "Your name has been removed. Your posts don't show a name."
    : 'Your name is saved.';
}

// What this screen knows on its own: the box says what the last answer said. It makes no claim about the account now,
// which another tab could have changed.
function nothingToSave(name: string | null): string {
  return name === null ? "There's no name here to remove." : 'There is no change to save.';
}
