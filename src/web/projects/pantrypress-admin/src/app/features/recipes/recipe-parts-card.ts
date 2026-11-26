import { DOCUMENT } from '@angular/common';
import {
  afterNextRender,
  ApplicationRef,
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  Injector,
  input,
  output,
  viewChild,
} from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  PpButton,
  PpField,
  PpFieldMessage,
  PpIconButton,
  PpTextarea,
  PpTextField,
  PpToaster,
} from '@pantrypress/ui';
import { ApiProblem } from '../../core/api/api-problem';
import { RecipeDetail } from '../../core/recipes/recipes-client';
import { ingredientFlag } from './recipe-parse-problems';
import {
  addGroup,
  appendPasted,
  ChosenGroup,
  countItems,
  Direction,
  findItem,
  GroupFields,
  insertItem,
  isBlank,
  keysOf,
  moveGroup,
  moveItem,
  PART_LIMITS,
  PART_TEXT_LIMITS,
  PartKind,
  partSlot,
  removeGroup,
  removeItem,
  restoreGroup,
  restoreItem,
  withoutKeys,
} from './recipe-parts';
import { GroupsForm, itemControls } from './recipe-parts-form';
import { RecipePaste } from './recipe-paste';

let instances = 0;

const WORDS: Readonly<
  Record<
    PartKind,
    {
      readonly heading: string;
      readonly item: string;
      readonly items: string;
      readonly add: string;
      readonly empty: string;
      readonly emptyLocked: string;
      readonly keys: string;
      readonly limit: string;
    }
  >
> = {
  ingredients: {
    heading: 'Ingredients',
    item: 'Ingredient',
    items: 'ingredients',
    add: 'Add an ingredient',
    empty: 'No ingredients yet. Add them one at a time, or paste a whole list.',
    emptyLocked: 'No ingredients yet.',
    keys: 'Press Enter for a new line. Alt+Up and Alt+Down (Option on a Mac) move a line.',
    limit: 'A recipe holds up to 200 ingredient lines.',
  },
  steps: {
    heading: 'Steps',
    item: 'Step',
    items: 'steps',
    add: 'Add a step',
    empty: 'No steps yet. Add them one at a time, or paste a whole list.',
    emptyLocked: 'No steps yet.',
    keys: 'Alt+Up and Alt+Down (Option on a Mac) move a step.',
    limit: 'A recipe holds up to 100 steps.',
  },
};

/**
 * One of the recipe editor's two lists (PP4.14): its ingredients (RCP-002) or its steps, in groups.
 *
 * - Every line is the blogger's words in a box of its own, saved exactly as typed. A line the server could not read is
 *   flagged under it, and kept as written.
 * - Lines and groups move by buttons, and by Alt+Up and Alt+Down in a line: never by dragging alone. Focus stays with
 *   what was moved, and where it went is said aloud.
 * - Removing anything with words in it can be undone.
 * - A whole list can be pasted, reviewed, and added (RCP-003).
 *
 * It changes nothing itself: every change goes up as the new groups (`partsChange`), and the editor puts them in its form
 * and its autosave. The groups come down again from the autosave, which holds the ids the server gave.
 */
@Component({
  selector: 'ppa-recipe-parts',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PpButton,
    PpField,
    PpFieldMessage,
    PpIconButton,
    PpTextarea,
    PpTextField,
    ReactiveFormsModule,
    RecipePaste,
  ],
  templateUrl: './recipe-parts-card.html',
  styleUrl: './recipe-parts-card.css',
})
export class RecipePartsCard {
  private readonly toaster = inject(PpToaster);
  private readonly injector = inject(Injector);
  private readonly document = inject(DOCUMENT);
  private readonly app = inject(ApplicationRef);
  protected readonly id = `ppa-parts-${(instances += 1)}`;

  readonly kind = input.required<PartKind>();
  /** The editor's form for this list, which the boxes are bound to. */
  readonly array = input.required<GroupsForm>();
  /** The list as the autosave holds it, ids included. */
  readonly groups = input.required<readonly GroupFields[]>();
  /** The server's last answer, which says which lines it could not read. */
  readonly base = input<RecipeDetail | null>(null);
  readonly locked = input(false);
  /** The editor's errors, by where they are shown. */
  readonly slots = input<Readonly<Record<string, string>>>({});
  readonly slug = input.required<string>();

  readonly partsChange = output<GroupFields[]>();
  readonly signedOut = output<ApiProblem>();

  /** Drawn only while the recipe can be changed. */
  private readonly paste = viewChild(RecipePaste);
  /** The one Undo this list offers at a time: a newer one replaces it, so they never pile up over the rows. */
  private undoToast: number | null = null;

  protected readonly words = computed(() => WORDS[this.kind()]);
  protected readonly textLimit = computed(() => PART_TEXT_LIMITS[this.kind()]);
  protected readonly headingLimit = PART_TEXT_LIMITS.heading;
  protected readonly count = computed(() => countItems(this.groups()));
  protected readonly atItemLimit = computed(() => this.count() >= PART_LIMITS[this.kind()].items);
  protected readonly atGroupLimit = computed(
    () => this.groups().length >= PART_LIMITS[this.kind()].groups,
  );
  /** Nothing in the list: no group, or one with no heading and no lines (all of them removed). */
  protected readonly isEmpty = computed(() => {
    const groups = this.groups();
    return (
      groups.length === 0 ||
      (groups.length === 1 && isBlank(groups[0].heading) && groups[0].items.length === 0)
    );
  });
  protected readonly existing = computed(() => ({
    groups: this.groups().length,
    items: this.count(),
  }));

  /** The form's controls by part key, found again whenever the list changes shape. */
  private readonly controls = computed(() => {
    this.groups();
    return itemControls(this.array());
  });

  /** Headings are asked for once there is more than one group, or one has a heading or an error. */
  protected readonly showHeadings = computed(
    () =>
      this.groups().length > 1 ||
      this.groups().some(
        (group) =>
          !isBlank(group.heading) || !!this.slots()[partSlot(this.kind(), { group: group.key })],
      ),
  );

  /**
   * The lines the server could not read, by key, with why in plain words. Only while the words in the box are still the
   * ones it read: a line being edited is read again when it is saved.
   */
  protected readonly flags = computed(() => {
    const flags = new Map<string, string>();
    const base = this.base();
    if (this.kind() !== 'ingredients' || base === null) {
      return flags;
    }
    const lines = new Map(
      base.ingredientGroups.flatMap((group) => group.lines).map((line) => [line.id, line]),
    );
    for (const group of this.groups()) {
      for (const item of group.items) {
        const line = item.id === null ? undefined : lines.get(item.id);
        if (line?.status === 'unparsed' && line.originalText === item.text) {
          flags.set(item.key, ingredientFlag(line.problem));
        }
      }
    }
    return flags;
  });

  protected readonly unreadSummary = computed(() => {
    const unread = this.flags().size;
    if (unread === 0) {
      return null;
    }
    return unread === 1
      ? "1 line couldn't be read. It's marked below and kept as you wrote it."
      : `${unread} lines couldn't be read. They're marked below and kept as you wrote them.`;
  });

  protected readonly sectionError = computed(() => this.slots()[this.kind()]);

  constructor() {
    // Lines a save just found unreadable are said aloud once; the ones there on opening are on the page to read.
    let before: number | null = null;
    effect(() => {
      const unread = this.flags().size;
      const summary = this.unreadSummary();
      if (before !== null && unread > before && summary !== null) {
        this.toaster.announce(summary);
      }
      before = unread;
    });
  }

  protected textControl(key: string): FormControl<string> {
    return this.controls().get(key) ?? new FormControl('', { nonNullable: true });
  }

  protected headingControl(groupKey: string): FormControl<string> {
    return this.controls().get(`group:${groupKey}`) ?? new FormControl('', { nonNullable: true });
  }

  protected itemError(key: string): string | undefined {
    return this.slots()[partSlot(this.kind(), { item: key })];
  }

  protected groupError(key: string): string | undefined {
    return this.slots()[partSlot(this.kind(), { group: key })];
  }

  /**
   * What a line or step is called: "Ingredient 3", or "Step 2 in For the filling" once there are groups. Inside a
   * sentence (`lower`), only the noun is lower-cased: the heading is the blogger's.
   */
  protected itemName(g: number, i: number, groups = this.groups(), lower = false): string {
    const noun = lower ? this.words().item.toLowerCase() : this.words().item;
    const name = `${noun} ${i + 1}`;
    return groups.length > 1 ? `${name} in ${this.groupName(g, groups)}` : name;
  }

  /** A group's heading, or its place when it has none. */
  protected groupName(g: number, groups = this.groups()): string {
    const heading = groups[g]?.heading ?? '';
    return isBlank(heading) ? `Group ${g + 1}` : heading.trim();
  }

  protected canMove(g: number, i: number, direction: Direction): boolean {
    const groups = this.groups();
    return direction === 'up'
      ? g > 0 || i > 0
      : g < groups.length - 1 || i < groups[g].items.length - 1;
  }

  protected elementId(what: string, key: string): string {
    return `${this.id}-${what}-${key}`;
  }

  // ---- Changes ----

  protected keydown(event: KeyboardEvent, key: string): void {
    if (this.locked() || event.isComposing) {
      return;
    }
    if (
      event.altKey &&
      !event.ctrlKey &&
      !event.metaKey &&
      (event.key === 'ArrowUp' || event.key === 'ArrowDown')
    ) {
      event.preventDefault();
      this.move(key, event.key === 'ArrowUp' ? 'up' : 'down', 'box');
      return;
    }
    if (
      this.kind() === 'ingredients' &&
      event.key === 'Enter' &&
      !event.shiftKey &&
      !event.altKey &&
      !event.ctrlKey &&
      !event.metaKey
    ) {
      event.preventDefault();
      const place = findItem(this.groups(), key);
      if (place !== null) {
        this.addItem(this.groups()[place.group].key, place.index + 1);
      }
    }
  }

  /** A list pasted into one line's box is read as a list, through the review, rather than squeezed onto one line. */
  protected pasted(event: ClipboardEvent): void {
    const text = event.clipboardData?.getData('text/plain') ?? '';
    if (this.locked() || !/[\r\n\u0085\u2028\u2029]/.test(text.trim())) {
      return;
    }
    event.preventDefault();
    this.paste()?.startWith(text);
  }

  protected move(key: string, direction: Direction, from: 'box' | 'button'): void {
    const moved = moveItem(this.groups(), key, direction);
    if (moved === null) {
      // The keys work at either end too; they say why nothing moved. A button there is disabled.
      this.toaster.announce(direction === 'up' ? 'Already first.' : 'Already last.');
      return;
    }
    this.partsChange.emit(moved.groups);
    const where = `${this.words().item.toLowerCase()} ${moved.to.index + 1}`;
    const group =
      moved.groups.length > 1 ? ` in ${this.groupName(moved.to.group, moved.groups)}` : '';
    this.toaster.announce(`Moved. Now ${where}${group}.`);
    if (from === 'box') {
      this.focusNow(this.elementId('item', key));
      return;
    }
    // The same button again, unless the move took it to the end it points at.
    const lastGroup = moved.groups.length - 1;
    const atEnd =
      direction === 'up'
        ? moved.to.group === 0 && moved.to.index === 0
        : moved.to.group === lastGroup &&
          moved.to.index === moved.groups[lastGroup].items.length - 1;
    const button = atEnd ? (direction === 'up' ? 'down' : 'up') : direction;
    this.focusNow(this.elementId(button, key));
  }

  protected moveGroup(key: string, direction: Direction): void {
    const moved = moveGroup(this.groups(), key, direction);
    if (moved === null) {
      return;
    }
    this.partsChange.emit(moved.groups);
    this.toaster.announce(
      `Moved. ${this.groupName(moved.to, moved.groups)} is now group ${moved.to + 1} of ${moved.groups.length}.`,
    );
    const atEnd = direction === 'up' ? moved.to === 0 : moved.to === moved.groups.length - 1;
    const button = atEnd ? (direction === 'up' ? 'down' : 'up') : direction;
    this.focusNow(this.elementId(`group-${button}`, key));
  }

  protected remove(key: string): void {
    const groups = this.groups();
    const place = findItem(groups, key);
    if (place === null) {
      return;
    }
    const group = groups[place.group];
    const part = group.items[place.index];
    const name = this.itemName(place.group, place.index);
    this.partsChange.emit(removeItem(groups, key));
    // Focus goes to the part that took its place, or the one before, or the group's add button.
    const next = group.items[place.index + 1] ?? group.items[place.index - 1];
    this.focusLater(
      next === undefined ? this.elementId('add', group.key) : this.elementId('item', next.key),
    );
    if (isBlank(part.text)) {
      this.toaster.announce(`${name} removed.`);
      return;
    }
    this.offerUndo(`${name} removed.`, 'info', () => {
      this.partsChange.emit(restoreItem(this.groups(), group.key, place.index, part));
      this.focusLater(this.elementId('item', part.key));
    });
  }

  protected removeGroup(key: string): void {
    const groups = this.groups();
    const index = groups.findIndex((group) => group.key === key);
    if (index < 0) {
      return;
    }
    const group = groups[index];
    const name = this.groupName(index);
    const next = removeGroup(groups, key);
    this.partsChange.emit(next);
    const after = next[index] ?? next[index - 1];
    this.focusLater(
      after === undefined ? this.elementId('add-first', 'list') : this.firstBoxOf(after, next),
    );
    const hasWords = !isBlank(group.heading) || group.items.some((item) => !isBlank(item.text));
    if (!hasWords) {
      this.toaster.announce(`${name} removed.`);
      return;
    }
    this.offerUndo(`${name} removed.`, 'info', () => {
      const back = restoreGroup(this.groups(), index, group);
      this.partsChange.emit(back);
      this.focusLater(this.firstBoxOf(group, back));
    });
  }

  protected addItem(groupKey: string, index?: number): void {
    if (this.atItemLimit()) {
      this.toaster.announce(this.words().limit);
      return;
    }
    const group = this.groups().find((g) => g.key === groupKey);
    const added = insertItem(this.groups(), groupKey, index ?? group?.items.length ?? 0);
    this.partsChange.emit(added.groups);
    this.focusLater(this.elementId('item', added.key));
  }

  protected addGroup(): void {
    if (this.atGroupLimit() || this.atItemLimit()) {
      return;
    }
    const added = addGroup(this.groups());
    this.partsChange.emit(added.groups);
    this.focusLater(this.firstBoxOf(added.group, added.groups));
  }

  /** The empty list's one action: a first line, in the list's one empty group if it has one. */
  protected addFirst(): void {
    const only = this.groups()[0];
    if (only !== undefined) {
      this.addItem(only.key);
    } else {
      this.addGroup();
    }
  }

  protected openPaste(): void {
    this.paste()?.start();
  }

  protected addPasted(chosen: ChosenGroup[]): void {
    const before = this.groups();
    const known = keysOf(before);
    const next = appendPasted(before, chosen);
    const added = new Set([...keysOf(next)].filter((key) => !known.has(key)));
    const pastedText = new Map(
      next
        .flatMap((group) => group.items)
        .filter((item) => added.has(item.key))
        .map((item) => [item.key, item.text]),
    );
    this.partsChange.emit(next);
    // Focus goes to the first line added, once the dialog has closed and let go of it.
    const first = next.flatMap((group) => group.items).find((item) => added.has(item.key));
    if (first !== undefined) {
      this.focusLater(this.elementId('item', first.key), true);
    }
    const count = chosen.reduce((sum, group) => sum + group.items.length, 0);
    const noun =
      this.kind() === 'ingredients'
        ? count === 1
          ? 'ingredient'
          : 'ingredients'
        : count === 1
          ? 'step'
          : 'steps';
    this.offerUndo(`Added ${count} ${noun}.`, 'success', () => {
      // A pasted line edited since is the person's work now, and stays; so does a group that still holds one.
      const groups = this.groups();
      const edited = new Set(
        groups
          .flatMap((group) => group.items)
          .filter((item) => pastedText.has(item.key) && pastedText.get(item.key) !== item.text)
          .map((item) => item.key),
      );
      const keep = new Set(
        groups
          .filter((group) => group.items.some((item) => edited.has(item.key)))
          .map((group) => group.key),
      );
      const remove = new Set([...added].filter((key) => !edited.has(key) && !keep.has(key)));
      this.partsChange.emit(withoutKeys(groups, remove));
      this.focusLater(this.elementId('paste', 'top'));
      this.focusLater(this.elementId('add-first', 'list'));
    });
  }

  /** Shows an Undo for the latest change, taking down the one before it. */
  private offerUndo(message: string, tone: 'info' | 'success', run: () => void): void {
    if (this.undoToast !== null) {
      this.toaster.dismiss(this.undoToast);
    }
    this.undoToast = this.toaster.show({ message, tone, action: { label: 'Undo', run } });
  }

  /** The first box in a group: its heading while headings are shown, else its first line, else its add button. */
  private firstBoxOf(group: GroupFields, groups: readonly GroupFields[]): string {
    if (groups.length > 1 || !isBlank(group.heading)) {
      return this.elementId('heading', group.key);
    }
    const first = group.items[0];
    return first === undefined
      ? this.elementId('add', group.key)
      : this.elementId('item', first.key);
  }

  /**
   * Focus at once, with the list drawn again now, for a move: moving a row moves its nodes, which loses focus, and a second
   * Alt+Up pressed before the next frame must still reach the box rather than the page.
   */
  private focusNow(id: string): void {
    this.app.tick();
    this.focus(id);
  }

  private focus(id: string): void {
    const target = this.document.getElementById(id);
    (target?.matches('input, textarea, button, a')
      ? target
      : target?.querySelector<HTMLElement>('input, textarea')
    )?.focus();
  }

  /**
   * Focus, once the list has been drawn again: a moved row's nodes may have been moved, which loses focus. After a dialog
   * (`afterDialog`), a turn later still, since a closing dialog gives focus back to its opener first. Nothing happens when
   * the element is not there, so a caller may name a choice of places in order of preference, last wins.
   */
  private focusLater(id: string, afterDialog = false): void {
    const focus = () => this.focus(id);
    afterNextRender(
      { write: () => (afterDialog ? setTimeout(focus) : focus()) },
      { injector: this.injector },
    );
  }
}
