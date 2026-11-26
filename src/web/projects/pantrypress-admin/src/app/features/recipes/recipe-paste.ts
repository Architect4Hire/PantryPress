import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  input,
  model,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  PpButton,
  PpCheckbox,
  PpDialog,
  PpField,
  PpFieldMessage,
  PpNotice,
  PpTextarea,
} from '@pantrypress/ui';
import { ApiProblem } from '../../core/api/api-problem';
import { MAX_PASTED_TEXT_LENGTH, RecipesClient } from '../../core/recipes/recipes-client';
import { ChosenGroup, isBlank, PartKind } from './recipe-parts';
import {
  chosen,
  chosenCount,
  ingredientReview,
  overLimit,
  Review,
  stepReview,
  toggleHeading,
  toggleItem,
} from './recipe-paste-review';

let instances = 0;

const WORDS: Readonly<
  Record<
    PartKind,
    {
      readonly heading: string;
      readonly label: string;
      readonly hint: string;
      readonly one: string;
      readonly many: string;
      /** Said after a heading's own words: “For the crust:” is an ingredient, not a heading. */
      readonly notHeading: string;
    }
  >
> = {
  ingredients: {
    heading: 'Paste ingredients',
    label: 'Your ingredients',
    hint: 'One ingredient on each line. A line like “For the crust:” starts a new group.',
    one: 'ingredient',
    many: 'ingredients',
    notHeading: 'is an ingredient, not a heading',
  },
  steps: {
    heading: 'Paste steps',
    label: 'Your steps',
    hint: 'One step on each line. Step numbers are taken off. A line like “For the filling:” starts a new group.',
    one: 'step',
    many: 'steps',
    notHeading: 'is a step, not a heading',
  },
};

/**
 * Paste-to-parse (RCP-003): the blogger pastes a list, sees what PantryPress read from it, chooses what to add, and adds
 * it to the recipe, where autosave saves it and the server reads every line again. Nothing is saved from here, and no
 * word is changed: a line goes in exactly as pasted, and a step without only its number.
 */
@Component({
  selector: 'ppa-recipe-paste',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PpButton,
    PpCheckbox,
    PpDialog,
    PpField,
    PpFieldMessage,
    PpNotice,
    PpTextarea,
    ReactiveFormsModule,
  ],
  templateUrl: './recipe-paste.html',
  styleUrl: './recipe-paste.css',
})
export class RecipePaste {
  private readonly recipes = inject(RecipesClient);
  private readonly injector = inject(Injector);
  private readonly id = `ppa-paste-${(instances += 1)}`;

  readonly kind = input.required<PartKind>();
  readonly slug = input.required<string>();
  /** What the recipe already holds, so the review can say when the paste would not fit. */
  readonly existing = input.required<{ readonly groups: number; readonly items: number }>();
  readonly open = model(false);
  /** The person chose what to add. */
  readonly added = output<ChosenGroup[]>();
  /** The session ended: the screen goes and signs in. */
  readonly signedOut = output<ApiProblem>();

  protected readonly maxLength = MAX_PASTED_TEXT_LENGTH;
  protected readonly text = new FormControl('', { nonNullable: true });
  protected readonly step = signal<'paste' | 'review'>('paste');
  protected readonly reading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly review = signal<Review | null>(null);
  /** Moves on every fresh start: an answer to a read from before it is dropped. */
  private generation = 0;

  private readonly box = viewChild<ElementRef<HTMLTextAreaElement>>('box');
  private readonly reviewHeading = viewChild<ElementRef<HTMLElement>>('reviewHeading');

  protected readonly words = computed(() => WORDS[this.kind()]);
  protected readonly count = computed(() => {
    const review = this.review();
    return review === null ? 0 : chosenCount(review);
  });
  protected readonly over = computed(() => {
    const review = this.review();
    return review === null ? null : overLimit(review, this.existing());
  });
  protected readonly addLabel = computed(() => {
    const count = this.count();
    const words = this.words();
    return `Add ${count} ${count === 1 ? words.one : words.many}`;
  });
  protected readonly summary = computed(() => {
    const review = this.review();
    if (review === null) {
      return '';
    }
    const words = this.words();
    const items = review.groups.reduce((sum, group) => sum + group.items.length, 0);
    const headed = review.groups.filter((group) => group.heading !== null).length;
    const flagged = review.groups.reduce(
      (sum, group) => sum + group.items.filter((item) => item.flag !== null).length,
      0,
    );
    const parts = [`We found ${items} ${items === 1 ? words.one : words.many}`];
    if (headed > 0) {
      parts[0] += ` under ${headed} ${headed === 1 ? 'heading' : 'headings'}`;
    }
    let sentence = `${parts[0]}.`;
    if (flagged > 0) {
      sentence += ` ${flagged} ${flagged === 1 ? 'is' : 'are'} marked for a look.`;
    }
    return `${sentence} Untick anything you don't want to add.`;
  });

  /** Starts the dialog fresh, keeping nothing from a paste before. */
  start(): void {
    this.generation += 1;
    this.reading.set(false);
    this.text.setValue('');
    this.step.set('paste');
    this.review.set(null);
    this.error.set(null);
    this.notice.set(null);
    this.open.set(true);
  }

  /** Starts the dialog with text already pasted somewhere else (a list pasted into one line's box), and reads it. */
  startWith(text: string): void {
    this.start();
    this.text.setValue(text);
    void this.read();
  }

  /** A heading's checkbox names the heading it changes, so each is told apart from the others. */
  protected headingLabel(headingOriginalText: string | null): string {
    return `“${(headingOriginalText ?? '').trim()}” ${this.words().notHeading}`;
  }

  protected messageId(key: string): string {
    return `${this.id}-${key}`;
  }

  protected async read(): Promise<void> {
    if (this.reading()) {
      return;
    }
    const text = this.text.value;
    if (isBlank(text)) {
      this.error.set(
        `Paste your ${this.kind() === 'ingredients' ? 'ingredients' : 'steps'} first.`,
      );
      this.focusBox();
      return;
    }
    this.error.set(null);
    this.notice.set(null);
    this.reading.set(true);
    const generation = this.generation;
    const review = await this.reviewOf(text, generation);
    if (generation !== this.generation) {
      // Cancelled and started again while this was being read: it belongs to a paste given up.
      return;
    }
    this.reading.set(false);
    if (review === null) {
      return;
    }
    this.review.set(review);
    this.step.set('review');
    afterNextRender(
      { write: () => this.reviewHeading()?.nativeElement.focus() },
      {
        injector: this.injector,
      },
    );
  }

  protected back(): void {
    this.step.set('paste');
    this.focusBox();
  }

  /** The paste box takes focus once drawn: going back to it, or an error under it, which is heard from there. */
  private focusBox(): void {
    afterNextRender(
      { write: () => this.box()?.nativeElement.focus() },
      { injector: this.injector },
    );
  }

  protected add(): void {
    const review = this.review();
    if (review === null || this.count() === 0 || this.over() !== null) {
      return;
    }
    this.added.emit(chosen(review));
    this.open.set(false);
  }

  protected toggleItem(key: string, include: boolean): void {
    this.review.update((review) => (review === null ? null : toggleItem(review, key, include)));
  }

  protected toggleHeading(key: string, asLine: boolean): void {
    this.review.update((review) => (review === null ? null : toggleHeading(review, key, asLine)));
  }

  /** What the server read from the paste, ready to review; null when it was refused, and the dialog says why. */
  private async reviewOf(text: string, generation: number): Promise<Review | null> {
    const refused = (problem: ApiProblem) => {
      if (generation === this.generation) {
        this.refused(problem);
      }
      return null;
    };
    if (this.kind() === 'ingredients') {
      const result = await this.recipes.pasteIngredients(this.slug(), text);
      return result.ok ? ingredientReview(result.value) : refused(result.problem);
    }
    const result = await this.recipes.pasteSteps(this.slug(), text);
    return result.ok ? stepReview(result.value) : refused(result.problem);
  }

  private refused(problem: ApiProblem): void {
    if (problem.status === 401) {
      this.open.set(false);
      this.signedOut.emit(problem);
      return;
    }
    const atText = problem.errors?.['text'];
    if (problem.status === 400 && atText !== undefined && atText.length > 0) {
      this.error.set(atText.join(' '));
      this.focusBox();
      return;
    }
    if (problem.status === 429) {
      this.notice.set(
        "You've pasted a lot in the last minute. Wait a moment, then choose Read the list again.",
      );
      return;
    }
    if (problem.status === 0 || problem.status >= 500) {
      this.notice.set("We couldn't read the list right now. Check your connection and try again.");
      return;
    }
    this.notice.set(problem.title);
  }
}
