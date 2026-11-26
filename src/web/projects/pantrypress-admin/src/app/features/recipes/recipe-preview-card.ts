import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  PpButton,
  PpField,
  PpNotice,
  PpProgress,
  PpRadioGroup,
  PpRadioOption,
  PpTextField,
  PpToaster,
} from '@pantrypress/ui';
import { ApiProblem } from '../../core/api/api-problem';
import {
  MAX_PREVIEW_SERVINGS,
  RecipeDetail,
  RecipeFraction,
  RecipePreview,
  RecipePreviewIssue,
  RecipePreviewUnits,
  RecipePreviewVariant,
  RecipesClient,
} from '../../core/recipes/recipes-client';
import {
  FixedSize,
  ISSUE_WORDS,
  listed,
  NOT_YET,
  POST_GIVES,
  SIZES,
  UNITS_WORDS,
  UNSCALED_WORDS,
} from './recipe-preview-words';

/** A size the person may choose: one of the card's fixed sizes, or a number of servings. */
export type PreviewSize = FixedSize | 'servings';

/** How long a change waits before the preview is asked for: a burst of saves or keystrokes asks once. */
export const PREVIEW_PAUSE_MS = 300;

const SERVINGS_LIMIT = MAX_PREVIEW_SERVINGS.toLocaleString('en-US');

/** What the servings box says when its words are no number of servings it can show. */
export const SERVINGS_ERROR = `Enter a whole number of servings from 1 to ${SERVINGS_LIMIT}.`;

/**
 * The recipe editor's preview (PP4.15; RCP-004, RCP-005, RCP-008): the recipe as last saved, as its card would show
 * readers, at each size and in each unit system, and what its search result would lack.
 *
 * - Everything shown is the server's (`RecipesClient.preview`): the scaled and converted lines, why a line is kept as
 *   written, and every issue with how much it matters and who supplies it. Nothing is scaled, converted, or judged here.
 * - It follows the saves: each new saved version is asked for once, after a short pause, and an answer to an older
 *   question is dropped. While a save is on its way, or a question is waiting or asked, it says "Updating".
 * - Switching size or units is instant, since every fixed variant comes at once; a number of servings is asked for,
 *   and going back to a fixed size asks nothing.
 * - When an update fails, the last preview stays, marked as possibly out of date, with Try again. When only a number of
 *   servings could not be shown, the card says that, and the rest of the preview stands.
 */
@Component({
  selector: 'ppa-recipe-preview',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PpButton,
    PpField,
    PpNotice,
    PpProgress,
    PpRadioGroup,
    PpTextField,
    ReactiveFormsModule,
  ],
  templateUrl: './recipe-preview-card.html',
  styleUrl: './recipe-preview-card.css',
})
export class RecipePreviewCard {
  private readonly recipes = inject(RecipesClient);
  private readonly toaster = inject(PpToaster);

  /** The site's slug, from the route. */
  readonly slug = input.required<string>();
  /** The recipe as the server last answered for it: what is saved. None for a recipe not made yet. */
  readonly recipe = input.required<RecipeDetail | null>();
  /** Whether a save is waiting or on its way, so what is saved is about to change. */
  readonly catchingUp = input(false);
  /** The session ended while asking. */
  readonly signedOut = output<ApiProblem>();

  protected readonly sizeControl = new FormControl<PreviewSize>('one', { nonNullable: true });
  protected readonly unitsControl = new FormControl<RecipePreviewUnits>('as-written', {
    nonNullable: true,
  });
  protected readonly servingsControl = new FormControl('', { nonNullable: true });

  protected readonly size = signal<PreviewSize>('one');
  protected readonly units = signal<RecipePreviewUnits>('as-written');
  private readonly servingsText = signal('');

  /** The last preview the server gave for this recipe. */
  protected readonly preview = signal<RecipePreview | null>(null);
  protected readonly asking = signal(false);
  /** A question is waiting out its pause. */
  private readonly scheduled = signal(false);
  /** Why the last ask for the recipe failed, in plain words; none after a success. */
  protected readonly failure = signal<string | null>(null);
  /** The server's word on the servings asked for, if it refused them. */
  private readonly servingsRefusal = signal<string | null>(null);
  /** A number of servings that could not be shown though the recipe's preview is current, and why. */
  protected readonly servingsTrouble = signal<{
    readonly servings: number;
    readonly message: string;
  } | null>(null);

  private asked = 0;
  private timer: ReturnType<typeof setTimeout> | null = null;
  private shownSlug: string | null = null;

  protected readonly unitsOptions: readonly PpRadioOption<RecipePreviewUnits>[] = (
    ['as-written', 'us', 'metric'] as const
  ).map((units) => ({ value: units, label: UNITS_WORDS[units] }));

  protected readonly sizeOptions = computed<readonly PpRadioOption<PreviewSize>[]>(() => [
    ...SIZES.map((s) => ({ value: s.size as PreviewSize, label: s.label })),
    ...(this.preview()?.offersServings ? [{ value: 'servings' as const, label: 'Servings' }] : []),
  ]);

  /** The servings typed, when they are a number the preview can show; none otherwise. */
  protected readonly servings = computed(() => readServings(this.servingsText()));

  protected readonly servingsError = computed(() => {
    if (this.size() !== 'servings' || this.servingsText().trim() === '') {
      return undefined;
    }
    return this.servings() === null ? SERVINGS_ERROR : (this.servingsRefusal() ?? undefined);
  });

  /** The servings to ask for: only while that size is chosen and the box holds a number. */
  private readonly askedServings = computed(() =>
    this.size() === 'servings' ? (this.servings() ?? undefined) : undefined,
  );

  protected readonly variant = computed<RecipePreviewVariant | null>(() => {
    const preview = this.preview();
    if (preview === null) {
      return null;
    }
    const size = this.size();
    const units = this.units();
    if (size === 'servings') {
      const servings = this.servings();
      return (
        preview.variants.find(
          (v) => v.servings !== null && v.servings === servings && v.units === units,
        ) ?? null
      );
    }
    const factor = SIZES.find((s) => s.size === size)!.factor;
    return (
      preview.variants.find(
        (v) => v.servings === null && v.units === units && same(v.factor, factor),
      ) ?? null
    );
  });

  /** What the card says while the servings typed are not shown: waiting, or why not; none once they are. */
  protected readonly servingsNote = computed<
    | { readonly kind: 'enter' | 'getting' | 'refused' }
    | { readonly kind: 'trouble'; readonly message: string }
    | null
  >(() => {
    if (this.size() !== 'servings' || this.variant() !== null) {
      return null;
    }
    const servings = this.servings();
    if (servings === null) {
      return { kind: 'enter' };
    }
    if (this.servingsRefusal() !== null) {
      return { kind: 'refused' };
    }
    const trouble = this.servingsTrouble();
    if (trouble !== null && trouble.servings === servings) {
      return { kind: 'trouble', message: trouble.message };
    }
    return { kind: 'getting' };
  });

  protected readonly troubleHeading = computed(
    () => `We couldn't show ${this.servings()} servings`,
  );

  protected readonly steps = computed(
    () => this.preview()?.steps.find((s) => s.units === this.units())?.groups ?? [],
  );

  protected readonly hasSteps = computed(() => this.steps().some((g) => g.steps.length > 0));
  protected readonly hasLines = computed(
    () => this.variant()?.ingredientGroups.some((g) => g.lines.length > 0) ?? false,
  );
  protected readonly showGroupHeadings = computed(
    () => (this.variant()?.ingredientGroups.length ?? 0) > 1,
  );
  protected readonly showStepHeadings = computed(() => this.steps().length > 1);

  /**
   * Whether what is shown is about to change: a save on its way, or a question waiting or asked. Never only because the
   * versions differ, which they may for good - a failed ask, or a newer save from somewhere else than the editor holds.
   */
  protected readonly updating = computed(
    () => this.catchingUp() || this.asking() || this.scheduled(),
  );

  private readonly issues = computed(() => this.preview()?.issues ?? []);
  protected readonly needed = computed(() => this.recipeIssues('required'));
  protected readonly richer = computed(() => this.recipeIssues('recommended'));
  /** What nothing here can close yet, said once as a fact. */
  protected readonly notYet = computed(() => this.issues().filter((i) => NOT_YET.includes(i.code)));
  /** The post's photo, asked for on its own: a post may not have one. */
  protected readonly postPhoto = computed(() =>
    this.issues().some((i) => i.from === 'the-post' && !POST_GIVES.includes(i.code)),
  );
  /** What the post gives the recipe, in one sentence; none when nothing is the post's. */
  protected readonly fromPost = computed(() => {
    const gives = this.issues().filter((i) => i.from === 'the-post' && POST_GIVES.includes(i.code));
    return gives.length === 0
      ? null
      : `The post it's published in gives it ${listed(gives.map((i) => ISSUE_WORDS[i.code]))}.`;
  });
  protected readonly ready = computed(
    () => this.preview() !== null && this.needed().length === 0 && this.richer().length === 0,
  );

  protected readonly unscaledWords = UNSCALED_WORDS;
  protected readonly photoWords = ISSUE_WORDS['image-missing'];
  protected readonly servingsHint = `A whole number, up to ${SERVINGS_LIMIT}.`;

  constructor() {
    const subscriptions = [
      this.sizeControl.valueChanges.subscribe((size) => {
        this.size.set(size);
        this.announce();
      }),
      this.unitsControl.valueChanges.subscribe((units) => {
        this.units.set(units);
        this.announce();
      }),
      this.servingsControl.valueChanges.subscribe((text) => {
        this.servingsRefusal.set(null);
        this.servingsTrouble.set(null);
        this.servingsText.set(text);
      }),
    ];

    // Each saved version, and each number of servings, is asked for once after a pause; a newer one replaces it.
    effect(() => {
      const recipe = this.recipe();
      const slug = this.slug();
      const servings = this.askedServings();
      untracked(() => this.schedule(slug, recipe, servings));
    });

    // A recipe whose yield stops offering servings goes back to 1×, so the choice never names a size it lacks.
    effect(() => {
      const preview = this.preview();
      if (preview !== null && !preview.offersServings && untracked(this.size) === 'servings') {
        untracked(() => this.sizeControl.setValue('one'));
      }
    });

    inject(DestroyRef).onDestroy(() => {
      subscriptions.forEach((s) => s.unsubscribe());
      this.cancel();
      this.asked++;
    });
  }

  protected retry(): void {
    const recipe = this.recipe();
    if (recipe !== null) {
      void this.ask(this.slug(), recipe, this.askedServings());
    }
  }

  protected issueWords(issue: RecipePreviewIssue): string {
    return ISSUE_WORDS[issue.code];
  }

  protected flagId(lineId: string): string {
    return `preview-flag-${lineId}`;
  }

  private recipeIssues(severity: 'required' | 'recommended'): readonly RecipePreviewIssue[] {
    return this.issues().filter(
      (i) => i.from === 'this-recipe' && i.severity === severity && !NOT_YET.includes(i.code),
    );
  }

  private schedule(slug: string, recipe: RecipeDetail | null, servings: number | undefined): void {
    this.cancel();
    if (recipe === null) {
      this.asked++;
      this.preview.set(null);
      this.asking.set(false);
      this.failure.set(null);
      return;
    }
    const current = this.preview();
    if (current?.recipeId !== recipe.id || this.shownSlug !== slug) {
      this.preview.set(null);
    } else if (
      current.version === recipe.version &&
      this.failure() === null &&
      (servings === undefined || current.variants.some((v) => v.servings === servings))
    ) {
      // What is asked for is already here: going back to a fixed size, or to servings just shown, asks nothing.
      return;
    }
    this.scheduled.set(true);
    this.timer = setTimeout(() => {
      this.timer = null;
      void this.ask(slug, recipe, servings);
    }, PREVIEW_PAUSE_MS);
  }

  private async ask(
    slug: string,
    recipe: RecipeDetail,
    servings: number | undefined,
  ): Promise<void> {
    this.cancel();
    const asked = ++this.asked;
    this.asking.set(true);
    const result = await this.recipes.preview(slug, recipe.id, servings);
    if (asked !== this.asked) {
      return;
    }
    this.asking.set(false);
    if (result.ok) {
      this.shownSlug = slug;
      this.preview.set(result.value);
      this.failure.set(null);
      this.servingsTrouble.set(null);
      if (servings !== undefined && this.size() === 'servings' && this.servings() === servings) {
        this.announce();
      }
      return;
    }
    const problem = result.problem;
    if (problem.status === 401) {
      this.signedOut.emit(problem);
      return;
    }
    const atServings = problem.errors?.['servings'];
    if (problem.status === 400 && atServings !== undefined && atServings.length > 0) {
      this.servingsRefusal.set(atServings.join(' '));
      return;
    }
    const current = this.preview();
    if (
      servings !== undefined &&
      current?.recipeId === recipe.id &&
      current.version === recipe.version
    ) {
      // The recipe's own preview is current; only this number of servings could not be shown.
      this.servingsTrouble.set({ servings, message: failureWords(problem) });
      return;
    }
    this.failure.set(failureWords(problem));
  }

  private cancel(): void {
    this.scheduled.set(false);
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
  }

  private announce(): void {
    const size = this.size();
    const units = UNITS_WORDS[this.units()];
    if (size !== 'servings') {
      this.toaster.announce(`Showing ${SIZES.find((s) => s.size === size)!.spoken}, ${units}.`);
      return;
    }
    const servings = this.servings();
    this.toaster.announce(
      servings === null || this.variant() === null
        ? 'Enter a number of servings.'
        : `Showing ${servings} servings, ${units}.`,
    );
  }
}

/** A whole number of servings from 1 to the preview's most, as typed; none for anything else. */
export function readServings(text: string): number | null {
  const trimmed = text.trim();
  if (!/^\d{1,4}$/.test(trimmed)) {
    return null;
  }
  const value = Number(trimmed);
  return value >= 1 && value <= MAX_PREVIEW_SERVINGS ? value : null;
}

function same(a: RecipeFraction, b: RecipeFraction): boolean {
  return a.numerator === b.numerator && a.denominator === b.denominator;
}

function failureWords(problem: ApiProblem): string {
  if (problem.status === 429) {
    return 'The preview has been asked for a lot in the last minute. Wait a moment, then choose Try again.';
  }
  if (problem.status === 0 || problem.status >= 500) {
    return "We couldn't update the preview. Check your connection and try again.";
  }
  return problem.title;
}
