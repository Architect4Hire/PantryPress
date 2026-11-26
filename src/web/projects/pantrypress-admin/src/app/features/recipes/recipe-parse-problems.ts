import { IngredientParseProblem, StepPasteProblem } from '../../core/recipes/recipes-client';

/**
 * Plain words for why a line could not be read (RCP-002). The line is never changed: it is kept exactly as written and
 * shown to readers that way. What the blogger loses is that its amount does not scale or convert, which `UNREAD_EFFECT`
 * says once after the reason.
 */
const INGREDIENT_REASONS: Readonly<Record<IngredientParseProblem, string>> = {
  empty: 'This line has no words in it.',
  'too-long': 'This line is longer than 500 characters.',
  'ill-formed-text': 'This line has a hidden character.',
  'unbalanced-parentheses': "A bracket in this line isn't closed.",
  'unreadable-quantity': "We couldn't read the amount in this line.",
  'reversed-range': 'The amount goes from more to less, like 3–2.',
  'quantity-out-of-range': 'The amount is too large for us to work with.',
  'ambiguous-quantity': 'The amount could be read more than one way.',
  'no-item': "We couldn't find the ingredient in this line.",
  'item-too-long': "The ingredient's name is too long for us to read.",
  'note-too-long': 'The note in this line is too long for us to read.',
};

/** What an unread line means for readers. */
export const UNREAD_EFFECT =
  "It's kept exactly as you wrote it, but its amount won't change when readers scale the recipe or switch units.";

/**
 * Lines the save refuses too (`RecipeText`, `MaxIngredientTextLength`): these are not kept as written until they are
 * fixed, so their flag says what to do instead of what readers will see.
 */
const MUST_FIX: Partial<Record<IngredientParseProblem, string>> = {
  'too-long': "It can't be saved as it is. Add it, then shorten it.",
  'ill-formed-text': "It can't be saved as it is. Add it, then type that part again.",
};

/** The flag shown under a line the server could not read: the reason, then what it means or what to do. */
export function ingredientFlag(problem: IngredientParseProblem | null): string {
  const reason = problem === null ? "We couldn't read this line." : INGREDIENT_REASONS[problem];
  return `${reason} ${(problem !== null && MUST_FIX[problem]) || UNREAD_EFFECT}`;
}

/** Why a pasted step is flagged in the review, and what the person can do. */
export const STEP_PASTE_REASONS: Readonly<Record<StepPasteProblem, string>> = {
  'no-text': "This line is only a step number, so there's no step to add.",
  'too-long': 'This step is longer than 2,000 characters. Add it, then shorten it.',
  'ill-formed-text':
    "This step has a hidden character that can't be saved. Add it, then type that part again.",
};
