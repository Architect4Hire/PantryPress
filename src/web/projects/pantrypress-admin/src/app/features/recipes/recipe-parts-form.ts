import { FormArray, FormControl, FormGroup } from '@angular/forms';
import { GroupFields, PartFields } from './recipe-parts';

/** One line or step in the editor's form: its key and id ride along, unseen, so the form's value is the part. */
export type ItemForm = FormGroup<{
  key: FormControl<string>;
  id: FormControl<string | null>;
  text: FormControl<string>;
}>;

export type GroupForm = FormGroup<{
  key: FormControl<string>;
  id: FormControl<string | null>;
  heading: FormControl<string>;
  items: FormArray<ItemForm>;
}>;

export type GroupsForm = FormArray<GroupForm>;

const QUIET = { emitEvent: false } as const;

function itemForm(item: PartFields): ItemForm {
  return new FormGroup({
    key: new FormControl(item.key, { nonNullable: true }),
    id: new FormControl<string | null>(item.id),
    text: new FormControl(item.text, { nonNullable: true }),
  });
}

function groupForm(group: GroupFields): GroupForm {
  return new FormGroup({
    key: new FormControl(group.key, { nonNullable: true }),
    id: new FormControl<string | null>(group.id),
    heading: new FormControl(group.heading, { nonNullable: true }),
    items: new FormArray<ItemForm>([]),
  });
}

/**
 * Makes the form hold `groups`, in their order, without counting it as an edit. A part already in the form keeps its
 * control, found by key wherever it was, so a moved line keeps its box (and the person's place in it); only new parts get
 * new controls.
 */
export function setGroups(array: GroupsForm, groups: readonly GroupFields[]): void {
  const groupsByKey = new Map<string, GroupForm>();
  const itemsByKey = new Map<string, ItemForm>();
  for (const group of array.controls) {
    groupsByKey.set(group.controls.key.value, group);
    for (const item of group.controls.items.controls) {
      itemsByKey.set(item.controls.key.value, item);
    }
  }
  const next = groups.map((group) => {
    const form = groupsByKey.get(group.key) ?? groupForm(group);
    setIfChanged(form.controls.id, group.id);
    setIfChanged(form.controls.heading, group.heading);
    const items = group.items.map((item) => {
      const control = itemsByKey.get(item.key) ?? itemForm(item);
      setIfChanged(control.controls.id, item.id);
      setIfChanged(control.controls.text, item.text);
      return control;
    });
    replaceAll(form.controls.items, items);
    return form;
  });
  replaceAll(array, next);
}

function setIfChanged<T>(control: FormControl<T>, value: T): void {
  if (control.value !== value) {
    control.setValue(value, QUIET);
  }
}

function replaceAll<T extends FormGroup>(array: FormArray<T>, controls: readonly T[]): void {
  const same =
    array.length === controls.length && controls.every((control, i) => array.at(i) === control);
  if (same) {
    return;
  }
  array.clear(QUIET);
  for (const control of controls) {
    array.push(control, QUIET);
  }
}

/** The text control of the part with `key`, if the form has it. */
export function itemControls(array: GroupsForm): ReadonlyMap<string, FormControl<string>> {
  const map = new Map<string, FormControl<string>>();
  for (const group of array.controls) {
    map.set(`group:${group.controls.key.value}`, group.controls.heading);
    for (const item of group.controls.items.controls) {
      map.set(item.controls.key.value, item.controls.text);
    }
  }
  return map;
}
