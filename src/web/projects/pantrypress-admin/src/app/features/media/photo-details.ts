import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  model,
  output,
  signal,
  untracked,
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import {
  PpButton,
  PpDialog,
  PpDrawer,
  PpField,
  PpNotice,
  PpSaveState,
  PpSaveStatus,
  PpStatusPill,
  PpTextarea,
  PpTextField,
  PpToaster,
} from '@pantrypress/ui';
import type { ApiProblem } from '../../core/api/api-problem';
import {
  MEDIA_LIMITS,
  MediaClient,
  type MediaPhoto,
  type MediaPhotoChange,
  type PhotoUse,
  type PhotoUsePlace,
  usesOf,
} from '../../core/media/media-client';
import { PhotoDrafts, type PhotoDraft, type PhotoFields } from '../../core/media/photo-drafts';
import { SessionClient } from '../../core/session/session-client';
import { signInFor } from '../../core/session/session-guards';
import { FocalPointControl, type FocalPoint as Point } from './focal-point';
import { bytesInWords, dimensions, photoState, typeInWords } from './photo-words';

/**
 * When the words are saved: a moment after the last change (frontend.md "Autosave"), and how long before a save that got
 * no answer is sent again. A test sets its own.
 */
export const PHOTO_SAVING = { delayMs: 1500, retryMs: 5000 };

export const ALT_TEXT_HINT =
  "Say what the photo shows, for people who can't see it. A post offers these words when it uses the photo, and keeps its own.";

const PLACE_WORDS: Readonly<Record<PhotoUsePlace, string>> = {
  'featured-image': 'featured image',
  'pinnable-image': 'Pinterest image',
  body: 'in the post',
  published: 'on your blog now',
};

type DeleteState =
  | { readonly kind: 'idle' }
  | { readonly kind: 'asking' }
  | { readonly kind: 'deleting' }
  | { readonly kind: 'in-use'; readonly uses: readonly PhotoUse[] };

/** A photo's words as the API takes them: empty is none. */
export function changeOf(version: string, fields: PhotoFields): MediaPhotoChange {
  const word = (text: string): string | null => (text === '' ? null : text);
  return {
    version,
    altText: word(fields.altText),
    caption: word(fields.caption),
    credit: word(fields.credit),
    focalX: fields.focalX,
    focalY: fields.focalY,
  };
}

/** A photo's words as the panel holds them. */
export function fieldsOf(photo: MediaPhoto): PhotoFields {
  return {
    altText: photo.altText ?? '',
    caption: photo.caption ?? '',
    credit: photo.credit ?? '',
    focalX: photo.focalX,
    focalY: photo.focalY,
  };
}

function sameFields(a: PhotoFields, b: PhotoFields): boolean {
  return (
    a.altText === b.altText &&
    a.caption === b.caption &&
    a.credit === b.credit &&
    a.focalX === b.focalX &&
    a.focalY === b.focalY
  );
}

/** Where a post using a photo uses it, in a phrase: "featured image and in the post". */
export function placesInWords(places: readonly PhotoUsePlace[]): string {
  const words = places.map((place) => PLACE_WORDS[place]);
  return words.length <= 1
    ? (words[0] ?? '')
    : `${words.slice(0, -1).join(', ')} and ${words[words.length - 1]}`;
}

/**
 * One photo of the library, in a drawer (PP6.9; MED-003, MED-004): its picture, what it is, where it stands, and its words
 * and focal point, which save themselves a moment after each change (frontend.md "Autosave") and are kept on this device
 * until the server has them (`PhotoDrafts`). A save that gets no answer is sent again exactly; a photo changed elsewhere
 * (`photo-changed`) is never saved over unasked: the person keeps their words over the newer ones, or takes the newer. A
 * photo the caller may not change (an Author's view of another's upload) shows its words read-only. Delete asks first; a
 * photo still used is not deleted, and the answer says which posts use it, with a link to each the caller may open.
 */
@Component({
  selector: 'ppa-photo-details',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    FocalPointControl,
    PpButton,
    PpDialog,
    PpDrawer,
    PpField,
    PpNotice,
    PpSaveStatus,
    PpStatusPill,
    PpTextarea,
    PpTextField,
  ],
  templateUrl: './photo-details.html',
  styleUrl: './photo-details.css',
})
export class PhotoDetails {
  readonly open = model(false);
  readonly photo = input<MediaPhoto | null>(null);
  readonly siteSlug = input.required<string>();
  /** Whether the caller may change and delete this photo: an Owner or Editor any, an Author their own (SITE-010). */
  readonly canChange = input(false);
  /** The time the screen judges a photo's waiting by. */
  readonly now = input(Date.now());
  readonly pictureMissing = input(false);
  /** The site's language and zone, for when it was uploaded. */
  readonly locale = input<string | null>(null);
  readonly timeZone = input<string | null>(null);

  /** The photo as the server now has it: its words saved, or read again. */
  readonly changed = output<MediaPhoto>();
  /** The photo is gone: deleted here, or found gone. */
  readonly deleted = output<string>();
  readonly pictureFailed = output<string>();

  private readonly media = inject(MediaClient);
  private readonly drafts = inject(PhotoDrafts);
  private readonly sessions = inject(SessionClient);
  private readonly toaster = inject(PpToaster);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly limits = MEDIA_LIMITS;
  protected readonly altHint = ALT_TEXT_HINT;
  protected readonly placesInWords = placesInWords;

  protected readonly form = new FormGroup({
    altText: new FormControl('', { nonNullable: true }),
    caption: new FormControl('', { nonNullable: true }),
    credit: new FormControl('', { nonNullable: true }),
  });
  protected readonly focal = signal<Point>({ x: 500, y: 500 });

  /** The photo as the server last answered for it, which the words were made on. */
  protected readonly base = signal<MediaPhoto | null>(null);
  protected readonly saveState = signal<PpSaveState>('saved');
  protected readonly saveDetail = signal<string | undefined>(undefined);
  /** The server has newer words than the ones these were typed on. */
  protected readonly conflict = signal(false);
  /** Why the words cannot be changed here, when they cannot. */
  protected readonly locked = signal<string | null>(null);
  protected readonly fieldErrors = signal<Readonly<Record<string, string>>>({});
  protected readonly removal = signal<DeleteState>({ kind: 'idle' });
  protected readonly confirmOpen = signal(false);
  /** Where the subject was when the photo was opened, so a move can be put back. */
  private readonly openedFocal = signal<Point | null>(null);
  protected readonly canPutBack = computed(() => {
    const opened = this.openedFocal();
    const now = this.focal();
    return !this.readonly() && opened !== null && (opened.x !== now.x || opened.y !== now.y);
  });

  protected readonly heading = computed(() => this.base()?.fileName ?? 'Photo');
  protected readonly state = computed(() => {
    const photo = this.base();
    return photo === null ? null : photoState(photo, this.now(), this.pictureMissing());
  });
  protected readonly previewUrl = computed(() => {
    const photo = this.base();
    const state = this.state();
    return photo !== null && photo.status === 'ready' && !this.pictureMissing() && state?.usable
      ? this.media.previewUrl(this.siteSlug(), photo.id)
      : null;
  });
  protected readonly readonly = computed(() => !this.canChange() || this.locked() !== null);
  protected readonly facts = computed(() => {
    const photo = this.base();
    if (photo === null) {
      return [];
    }
    const size = dimensions(photo);
    return [
      { term: 'Type', value: typeInWords(photo.type) },
      { term: 'File size', value: bytesInWords(photo.sizeBytes) },
      ...(size === null ? [] : [{ term: 'Size', value: `${size} pixels` }]),
      { term: 'Uploaded', value: this.when(photo.createdAt) },
    ];
  });

  private timer: ReturnType<typeof setTimeout> | null = null;
  private saving = false;
  /** Set while the form is filled from a photo or a draft, so filling it is never taken for an edit. */
  private filling = false;

  constructor() {
    effect(() => {
      const photo = this.photo();
      const open = this.open();
      untracked(() => {
        if (open && photo !== null && photo.id !== this.base()?.id) {
          this.begin(photo);
        } else if (open && photo !== null && this.saveState() === 'saved' && !this.conflict()) {
          // The library read the photo again (its status moved): the panel takes it while nothing here is unsaved.
          if (
            photo.version === this.base()?.version ||
            sameFields(this.fields(), fieldsOf(this.base() ?? photo))
          ) {
            this.base.set(photo);
          }
        }
      });
    });
    effect(() => {
      if (!this.open()) {
        untracked(() => this.flush());
      }
    });
    this.form.valueChanges.subscribe(() => this.edited());
    inject(DestroyRef).onDestroy(() => this.flush());
  }

  /** Whether anything typed is not yet with the server. */
  hasUnsaved(): boolean {
    return this.saveState() !== 'saved' || this.conflict();
  }

  protected moveFocus(point: Point): void {
    this.focal.set(point);
    this.edited();
  }

  /** Keep my words: read the photo again and save them over its newer version. */
  protected async keepMine(): Promise<void> {
    const photo = await this.reread();
    if (photo === null) {
      return;
    }
    this.conflict.set(false);
    this.base.set(photo);
    this.changed.emit(photo);
    this.writeDraft(null);
    void this.save();
  }

  /** Use the newer words: read the photo again and show it, setting the typed words aside. */
  protected async takeNewer(): Promise<void> {
    const photo = await this.reread();
    if (photo === null) {
      return;
    }
    const mine = this.fields();
    this.conflict.set(false);
    this.fill(photo, fieldsOf(photo));
    this.removeDraft();
    this.changed.emit(photo);
    this.toaster.show({
      message: 'Showing the newer words.',
      tone: 'info',
      action: {
        label: 'Undo',
        run: () => {
          this.fill(photo, mine);
          this.edited();
        },
      },
    });
  }

  protected askDelete(): void {
    this.removal.set({ kind: 'asking' });
    this.confirmOpen.set(true);
  }

  protected async confirmDelete(): Promise<void> {
    const photo = this.base();
    if (photo === null || this.removal().kind === 'deleting') {
      return;
    }
    this.removal.set({ kind: 'deleting' });
    // One key per press: a retry of this press would send it again, and a new press is a new key.
    const result = await this.media.delete(
      this.siteSlug(),
      photo.id,
      `photo-delete-${crypto.randomUUID()}`,
    );
    if (result.ok) {
      this.confirmOpen.set(false);
      this.removal.set({ kind: 'idle' });
      this.gone(photo, `“${photo.fileName}” was deleted.`);
      return;
    }
    const uses = usesOf(result.problem);
    if (uses !== null) {
      this.removal.set({ kind: 'in-use', uses });
      // The button pressed has gone: focus waits on the one that took its place.
      afterNextRender(
        () =>
          [...this.host.nativeElement.querySelectorAll<HTMLButtonElement>('pp-dialog button')]
            .find((button) => button.textContent?.trim() === 'OK')
            ?.focus(),
        { injector: this.injector },
      );
      this.toaster.announce(
        `This photo is still used in ${uses.length === 1 ? '1 post' : `${uses.length} posts`}. Nothing was deleted.`,
      );
      return;
    }
    this.confirmOpen.set(false);
    this.removal.set({ kind: 'idle' });
    if (!(await this.refused(result.problem))) {
      this.toaster.show({
        message: result.problem.title,
        tone:
          result.problem.status === 0 ||
          result.problem.status === 429 ||
          result.problem.status >= 500
            ? 'info'
            : 'danger',
      });
    }
  }

  protected postLink(use: PhotoUse): string[] | null {
    return use.id === null ? null : ['/dashboard/sites', this.siteSlug(), 'posts', use.id];
  }

  /** The subject goes back to where it was when the photo was opened, and is saved there. */
  protected putSubjectBack(): void {
    const opened = this.openedFocal();
    if (opened !== null) {
      this.moveFocus(opened);
      this.toaster.announce('The subject is back where it was.');
    }
  }

  private begin(photo: MediaPhoto): void {
    this.flush();
    this.openedFocal.set({ x: photo.focalX, y: photo.focalY });
    this.conflict.set(false);
    this.locked.set(null);
    this.fieldErrors.set({});
    this.removal.set({ kind: 'idle' });
    const draft = this.readDraft(photo.id);
    if (draft === null || !this.canChange()) {
      this.fill(photo, fieldsOf(photo));
      this.saveState.set('saved');
      return;
    }
    this.fill(photo, draft.fields);
    if (draft.outstanding !== null) {
      // It may have landed: it goes again exactly, before anything newer.
      void this.send(draft.outstanding.key, draft.outstanding.change);
    } else if (draft.baseVersion !== photo.version && !sameFields(draft.fields, fieldsOf(photo))) {
      this.conflict.set(true);
      this.saveState.set('failed');
      this.saveDetail.set('Your words were not saved: this photo changed since.');
    } else if (!sameFields(draft.fields, fieldsOf(photo))) {
      this.saveState.set('pending');
      this.schedule(0);
    } else {
      this.removeDraft();
      this.saveState.set('saved');
    }
  }

  private fill(photo: MediaPhoto, fields: PhotoFields): void {
    this.filling = true;
    this.base.set(photo);
    this.form.setValue({ altText: fields.altText, caption: fields.caption, credit: fields.credit });
    this.focal.set({ x: fields.focalX, y: fields.focalY });
    this.filling = false;
  }

  private fields(): PhotoFields {
    const value = this.form.getRawValue();
    return { ...value, focalX: this.focal().x, focalY: this.focal().y };
  }

  private edited(): void {
    const photo = this.base();
    if (this.filling || photo === null || this.readonly()) {
      return;
    }
    this.fieldErrors.set({});
    this.writeDraft(this.readDraft(photo.id)?.outstanding ?? null);
    if (this.conflict()) {
      return;
    }
    this.saveState.set('pending');
    this.saveDetail.set(undefined);
    this.schedule(PHOTO_SAVING.delayMs);
  }

  private schedule(delay: number): void {
    if (this.timer !== null) {
      clearTimeout(this.timer);
    }
    this.timer = setTimeout(() => {
      this.timer = null;
      void this.save();
    }, delay);
  }

  /** Sends what is typed now, unless a save is still out: that one's answer sends the rest. */
  private async save(): Promise<void> {
    const photo = this.base();
    if (photo === null || this.saving || this.conflict() || this.readonly()) {
      return;
    }
    const fields = this.fields();
    if (sameFields(fields, fieldsOf(photo))) {
      this.removeDraft();
      this.saveState.set('saved');
      return;
    }
    await this.send(`photo-words-${crypto.randomUUID()}`, changeOf(photo.version, fields));
  }

  private async send(key: string, change: MediaPhotoChange): Promise<void> {
    const photo = this.base();
    if (photo === null) {
      return;
    }
    this.saving = true;
    this.saveState.set('saving');
    this.writeDraft({ key, change, sentAt: new Date().toISOString() });
    const result = await this.media.update(this.siteSlug(), photo.id, change, key);
    this.saving = false;
    if (this.base()?.id !== photo.id) {
      return;
    }

    if (result.ok) {
      this.base.set(result.value);
      this.changed.emit(result.value);
      this.saveDetail.set(undefined);
      if (sameFields(this.fields(), fieldsOf(result.value))) {
        this.removeDraft();
        this.saveState.set('saved');
      } else {
        // Typed while it was out: saved next, on the version it answered.
        this.writeDraft(null);
        this.saveState.set('pending');
        this.schedule(0);
      }
      return;
    }

    const problem = result.problem;
    if (problem.status === 0 || problem.status >= 500 || problem.status === 429) {
      // No answer, or none it could keep: the very same save goes again, since it may have landed.
      this.saveState.set('retrying');
      this.saveDetail.set("We'll keep trying. Your words are kept on this device.");
      this.retryLater(key, change, problem.retryAfter);
      return;
    }

    this.writeDraft(null);
    if (problem.code === 'photo-changed') {
      this.conflict.set(true);
      this.saveState.set('failed');
      this.saveDetail.set('Your words were not saved: this photo changed since.');
    } else if (problem.status === 400 && problem.errors !== undefined) {
      this.fieldErrors.set(
        Object.fromEntries(
          Object.entries(problem.errors).map(([field, messages]) => [
            field.charAt(0).toLowerCase() + field.slice(1),
            messages[0] ?? '',
          ]),
        ),
      );
      this.saveState.set('failed');
      this.saveDetail.set('Fix the words marked below.');
    } else if (!(await this.refused(problem))) {
      this.saveState.set('failed');
      this.saveDetail.set(problem.title);
    }
  }

  private retryLater(key: string, change: MediaPhotoChange, seconds?: number): void {
    if (this.timer !== null) {
      clearTimeout(this.timer);
    }
    this.timer = setTimeout(
      () => {
        this.timer = null;
        void this.send(key, change);
      },
      seconds === undefined ? PHOTO_SAVING.retryMs : seconds * 1000,
    );
  }

  /** A refusal that ends the panel's work: signed out, not this caller's to change, or the photo gone. */
  private async refused(problem: ApiProblem): Promise<boolean> {
    const photo = this.base();
    if (problem.status === 401) {
      await this.router.navigateByUrl(signInFor(this.router, this.router.url, problem));
      return true;
    }
    if (problem.code === 'photo-not-yours') {
      this.removeDraft();
      this.locked.set(problem.title);
      this.saveState.set('saved');
      return true;
    }
    if (problem.code === 'photo-not-found' && photo !== null) {
      this.gone(photo, `“${photo.fileName}” is no longer in your library.`);
      return true;
    }
    return false;
  }

  private gone(photo: MediaPhoto, words: string): void {
    this.removeDraft();
    this.saveState.set('saved');
    // Said first, so the screen knows the card is going before the drawer gives focus back to it.
    this.deleted.emit(photo.id);
    this.open.set(false);
    this.toaster.show({ message: words, tone: 'success' });
  }

  private async reread(): Promise<MediaPhoto | null> {
    const photo = this.base();
    if (photo === null) {
      return null;
    }
    const result = await this.media.get(this.siteSlug(), photo.id);
    if (result.ok) {
      return result.value;
    }
    if (!(await this.refused(result.problem))) {
      this.toaster.show({ message: result.problem.title, tone: 'danger' });
    }
    return null;
  }

  /** Leaving: anything waiting to be saved is sent now, and the draft keeps it until the server has it. */
  private flush(): void {
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
      if (this.saveState() === 'pending') {
        void this.save();
      }
    }
  }

  private account(): string | null {
    return this.sessions.session()?.accountId ?? null;
  }

  private readDraft(photoId: string): PhotoDraft | null {
    const account = this.account();
    return account === null ? null : this.drafts.read(account, this.siteSlug(), photoId);
  }

  private writeDraft(outstanding: PhotoDraft['outstanding']): void {
    const account = this.account();
    const photo = this.base();
    if (account === null || photo === null) {
      return;
    }
    this.drafts.write(account, this.siteSlug(), {
      photoId: photo.id,
      baseVersion: photo.version,
      fields: this.fields(),
      outstanding,
    });
  }

  private removeDraft(): void {
    const account = this.account();
    const photo = this.base();
    if (account !== null && photo !== null) {
      this.drafts.remove(account, this.siteSlug(), photo.id);
    }
  }

  private when(at: string): string {
    try {
      return new Intl.DateTimeFormat(this.locale() || undefined, {
        dateStyle: 'medium',
        timeStyle: 'short',
        timeZone: this.timeZone() || undefined,
      }).format(new Date(at));
    } catch {
      return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(
        new Date(at),
      );
    }
  }
}
