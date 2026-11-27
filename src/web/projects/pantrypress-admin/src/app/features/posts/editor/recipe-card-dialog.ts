import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  model,
  output,
  signal,
  untracked,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  PpButton,
  PpDialog,
  PpEmptyState,
  PpField,
  PpNotice,
  PpProgress,
  PpRadioGroup,
  type PpRadioOption,
  PpSearchField,
  PpTextField,
} from '@pantrypress/ui';
import {
  type RecipeContent,
  RecipesClient,
  type RecipeSummary,
} from '../../../core/recipes/recipes-client';

/** A recipe chosen for a card: its id, and its title for the card in the editor. */
export interface ChosenRecipe {
  readonly recipeId: string;
  readonly title: string;
}

type Results =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly items: readonly RecipeSummary[] }
  | { readonly kind: 'failed'; readonly title: string };

/** A recipe made from its title alone: everything else is filled in later, in the recipe editor. */
export function recipeNamed(title: string): RecipeContent {
  return {
    title,
    summary: null,
    yield: null,
    yieldUnit: null,
    prepMinutes: null,
    cookMinutes: null,
    additionalMinutes: null,
    additionalTimeLabel: null,
    videoUrl: null,
    nutrition: null,
    ingredientGroups: [],
    stepGroups: [],
    equipment: [],
    notes: [],
    keywords: [],
    courses: [],
    cuisines: [],
    diets: [],
    allergens: [],
  };
}

/** How many recipes the picker shows at once; a search finds the rest. */
const PAGE = 20;

/** The title box's own limit; the server's is the rule (`RecipeLimits`). */
const MAX_TITLE = 200;

/**
 * Choosing the recipe a recipe card shows (PP5.10, RCP-009): one of the site's own recipes, found by its title, or a new
 * one made here from a title alone. A card names its recipe and never copies it, so one recipe can be in many posts and
 * an edit to it reaches every one; the server checks the recipe is this site's when the post is saved (PP5.6).
 */
@Component({
  selector: 'ppa-recipe-card-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    PpButton,
    PpDialog,
    PpEmptyState,
    PpField,
    PpNotice,
    PpProgress,
    PpRadioGroup,
    PpSearchField,
    PpTextField,
  ],
  template: `
    <pp-dialog
      [(open)]="open"
      [heading]="current() ? 'Change recipe card' : 'Add a recipe card'"
      size="lg"
    >
      <div class="body">
        <pp-search-field
          label="Find a recipe"
          hint="Search your recipes by title."
          [(query)]="query"
          (searched)="search($event)"
        />
        @switch (results().kind) {
          @case ('loading') {
            <pp-progress label="Looking for recipes" />
          }
          @case ('failed') {
            <pp-notice tone="danger" heading="Your recipes couldn't be loaded" announce>
              <p class="text">{{ failure() }}</p>
              <button pp-button size="sm" (click)="search(query())">Try again</button>
            </pp-notice>
          }
          @case ('ready') {
            <p class="text" role="status">{{ found() }}</p>
            @if (options().length === 0) {
              <pp-empty-state
                [heading]="query() ? 'No recipe has that title' : 'No recipes yet'"
                description="Make one below, and fill it in from your recipes afterwards."
                [level]="3"
              />
            } @else {
              <pp-radio-group legend="Recipe" [options]="options()" [formControl]="picked" />
            }
          }
        }
        <section class="make" aria-labelledby="make-recipe-heading">
          <h3 class="make-heading" id="make-recipe-heading">Or make a new recipe</h3>
          <pp-field label="Recipe title" [error]="makeError() ?? undefined">
            <input pp-text-field type="text" [formControl]="title" [attr.maxlength]="maxTitle" />
          </pp-field>
          <div>
            <button
              pp-button
              [variant]="options().length === 0 ? 'primary' : 'secondary'"
              [busy]="making()"
              (click)="make()"
            >
              Make it and add the card
            </button>
          </div>
        </section>
      </div>
      <div ppDialogActions class="actions">
        @if (current()) {
          <button pp-button variant="quiet" (click)="removeCard()">Remove card</button>
        }
        <button pp-button (click)="open.set(false)">Cancel</button>
        @if (options().length > 0) {
          <button pp-button variant="primary" [disabled]="picked.value === null" (click)="choose()">
            {{ current() ? 'Use this recipe' : 'Add card' }}
          </button>
        }
      </div>
    </pp-dialog>
  `,
  styles: `
    .body,
    .make {
      display: grid;
      gap: var(--space-4);
    }
    .make {
      padding-block-start: var(--space-4);
      border-block-start: 1px solid var(--line-subtle);
    }
    .make-heading {
      margin: 0;
      font-size: var(--text-2);
      font-weight: 600;
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
      justify-content: flex-end;
    }
    .text {
      margin: 0 0 var(--space-2);
    }
  `,
})
export class RecipeCardDialog {
  readonly open = model(false);
  /** The recipe the card being changed shows; null to add a card. */
  readonly current = input<string | null>(null);
  readonly siteSlug = input<string | null>(null);

  readonly chosen = output<ChosenRecipe>();
  readonly remove = output<void>();

  private readonly recipes = inject(RecipesClient);

  protected readonly maxTitle = MAX_TITLE;
  protected readonly query = signal('');
  protected readonly results = signal<Results>({ kind: 'loading' });
  protected readonly picked = new FormControl<string | null>(null);
  protected readonly title = new FormControl('', { nonNullable: true });
  protected readonly making = signal(false);
  protected readonly makeError = signal<string | null>(null);
  /** One key per recipe made: kept while the same title is retried, so a lost answer never makes it twice. */
  private makeKey: { readonly title: string; readonly key: string } | null = null;

  protected readonly options = computed<readonly PpRadioOption<string>[]>(() => {
    const results = this.results();
    return results.kind === 'ready'
      ? results.items.map((recipe) => ({
          value: recipe.id,
          label: recipe.title,
          hint: recipe.archivedAt !== null ? 'Archived' : undefined,
        }))
      : [];
  });
  /** What the search found, said aloud as it arrives. */
  protected readonly found = computed(() => {
    const results = this.results();
    if (results.kind !== 'ready') {
      return '';
    }
    const count = results.items.length;
    if (count === 0) {
      return '';
    }
    const words = count === 1 ? '1 recipe' : `${count} recipes`;
    return count >= PAGE ? `Showing the first ${PAGE}. Search to find others.` : `${words} found.`;
  });

  protected readonly failure = computed(() => {
    const results = this.results();
    return results.kind === 'failed' ? results.title : '';
  });

  constructor() {
    effect(() => {
      if (this.open()) {
        untracked(() => {
          this.query.set('');
          this.title.setValue('');
          this.makeError.set(null);
          this.picked.setValue(this.current());
          void this.search('');
        });
      }
    });
  }

  protected async search(query: string): Promise<void> {
    const slug = this.siteSlug();
    if (slug === null) {
      this.results.set({ kind: 'ready', items: [] });
      return;
    }
    this.results.set({ kind: 'loading' });
    const text = query.trim();
    const result = await this.recipes.list(slug, {
      limit: PAGE,
      ...(text ? { search: text } : {}),
    });
    this.results.set(
      result.ok
        ? { kind: 'ready', items: result.value.items }
        : { kind: 'failed', title: result.problem.title },
    );
  }

  protected choose(): void {
    const id = this.picked.value;
    const results = this.results();
    const recipe =
      results.kind === 'ready' ? results.items.find((item) => item.id === id) : undefined;
    if (id === null) {
      return;
    }
    this.open.set(false);
    this.chosen.emit({ recipeId: id, title: recipe?.title ?? '' });
  }

  protected async make(): Promise<void> {
    const slug = this.siteSlug();
    const title = this.title.value.trim();
    if (title === '') {
      this.makeError.set('Give the recipe a title.');
      return;
    }
    if (slug === null || this.making()) {
      return;
    }
    if (this.makeKey?.title !== title) {
      this.makeKey = { title, key: `recipe-card-new-${crypto.randomUUID()}` };
    }
    this.making.set(true);
    this.makeError.set(null);
    const result = await this.recipes.create(slug, recipeNamed(title), this.makeKey.key);
    this.making.set(false);
    if (!result.ok) {
      this.makeError.set(result.problem.errors?.['title']?.[0] ?? result.problem.title);
      // A refusal is final for its key, and the next try is a new one. No answer, a server fault, a request still
      // running under this key, a timeout, or a rate limit are not: the same key goes again, so one recipe is made.
      const status = result.problem.status;
      const again =
        status === 0 ||
        status >= 500 ||
        status === 408 ||
        status === 429 ||
        (status === 409 && result.problem.code === 'idempotency-key-in-use');
      if (!again) {
        this.makeKey = null;
      }
      return;
    }
    this.makeKey = null;
    this.open.set(false);
    this.chosen.emit({ recipeId: result.value.id, title: result.value.title });
  }

  protected removeCard(): void {
    this.open.set(false);
    this.remove.emit();
  }
}
