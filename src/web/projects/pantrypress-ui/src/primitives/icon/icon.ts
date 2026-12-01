import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/**
 * Every icon the library draws, by name. A closed set: a screen asks for a name, never brings its own drawing, so every
 * icon shares one stroke, one grid, and one look.
 */
export type PpIconName =
  | 'sites'
  | 'overview'
  | 'recipes'
  | 'posts'
  | 'pages'
  | 'media'
  | 'design'
  | 'settings'
  | 'members'
  | 'plus'
  | 'search'
  | 'external'
  | 'account'
  | 'sign-out'
  | 'arrow-right'
  | 'selector'
  | 'bold'
  | 'italic'
  | 'link'
  | 'undo'
  | 'redo'
  | 'list-bulleted'
  | 'list-numbered'
  | 'quote'
  | 'menu';

/** Each icon as path data on a 24 by 24 grid, drawn with a round 1.75 stroke and no fill. */
const PATHS: Readonly<Record<PpIconName, readonly string[]>> = {
  sites: [
    'M3 12h18',
    'M12 3a14 14 0 0 1 0 18',
    'M12 3a14 14 0 0 0 0 18',
    'M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18',
  ],
  overview: ['M4 4h6v6H4z', 'M14 4h6v6h-6z', 'M4 14h6v6H4z', 'M14 14h6v6h-6z'],
  recipes: [
    'M4 19.5V5a2 2 0 0 1 2-2h14v14H6.5A2.5 2.5 0 0 0 4 19.5z',
    'M4 19.5A2.5 2.5 0 0 0 6.5 22H20v-5',
    'M9 8h7',
    'M9 11.5h5',
  ],
  posts: [
    'M14 3H6a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9z',
    'M14 3v6h6',
    'M8 13h8',
    'M8 17h5',
  ],
  pages: ['M4 5h16', 'M4 12h16', 'M4 19h10'],
  media: [
    'M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z',
    'M8.5 10a1.5 1.5 0 1 0 0-3a1.5 1.5 0 0 0 0 3z',
    'M21 15l-5-5L5 21',
  ],
  design: [
    'M12 3a9 9 0 0 0 0 18c1.1 0 1.8-.8 1.8-1.8c0-.5-.2-.9-.5-1.2c-.3-.3-.5-.7-.5-1.2c0-1 .8-1.8 1.8-1.8H16a5 5 0 0 0 5-5c0-3.9-4-7-9-7z',
    'M7.5 11.5h.01',
    'M10.5 7.5h.01',
    'M15 8h.01',
  ],
  settings: ['M4 7h10', 'M18 7h2', 'M4 17h4', 'M12 17h8', 'M16 5v4', 'M10 15v4'],
  members: [
    'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2',
    'M9 11a4 4 0 1 0 0-8a4 4 0 0 0 0 8z',
    'M22 21v-2a4 4 0 0 0-3-3.9',
    'M16 3.1a4 4 0 0 1 0 7.8',
  ],
  plus: ['M12 5v14', 'M5 12h14'],
  search: ['M11 18a7 7 0 1 0 0-14a7 7 0 0 0 0 14z', 'M20 20l-4-4'],
  external: ['M14 4h6v6', 'M20 4l-9 9', 'M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5'],
  account: ['M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2', 'M12 11a4 4 0 1 0 0-8a4 4 0 0 0 0 8z'],
  'sign-out': ['M15 4h3a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-3', 'M10 17l-5-5l5-5', 'M5 12h11'],
  'arrow-right': ['M5 12h14', 'M13 6l6 6l-6 6'],
  selector: ['M8 9l4-4l4 4', 'M8 15l4 4l4-4'],
  bold: ['M7 5h6a3.5 3.5 0 0 1 0 7H7z', 'M7 12h7a3.5 3.5 0 0 1 0 7H7z'],
  italic: ['M10 5h8', 'M6 19h8', 'M14 5l-4 14'],
  link: [
    'M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1',
    'M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1',
  ],
  undo: ['M9 14l-5-5l5-5', 'M4 9h10.5a5.5 5.5 0 0 1 0 11H11'],
  redo: ['M15 14l5-5l-5-5', 'M20 9H9.5a5.5 5.5 0 0 0 0 11H13'],
  'list-bulleted': ['M9 6h11', 'M9 12h11', 'M9 18h11', 'M4.5 6h.01', 'M4.5 12h.01', 'M4.5 18h.01'],
  'list-numbered': [
    'M10 6h10',
    'M10 12h10',
    'M10 18h10',
    'M4 5l1.5-1v5',
    'M4 14.5a1.5 1.5 0 1 1 2.5 1.1L4 18h3',
  ],
  quote: ['M5 17a3 3 0 0 0 3-3V8H4v6h3', 'M14 17a3 3 0 0 0 3-3V8h-4v6h3'],
  menu: ['M4 7h16', 'M4 12h16', 'M4 17h16'],
};

/**
 * Every name there is, in the order they are drawn: taken from the drawings themselves, so a gallery that lists them
 * all (the showcase) can never fall behind the set.
 */
export const PP_ICON_NAMES: readonly PpIconName[] = Object.keys(PATHS) as PpIconName[];

/**
 * A line icon from the library's closed set (`PpIconName`), in the current text color. It is always decoration: hidden
 * from assistive technology and never focusable, so the words beside it carry the meaning, and an icon-only control
 * names itself (`aria-label`) on the control, not here. `size` is in CSS pixels; 20 sits beside body text.
 */
@Component({
  selector: 'pp-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg
      viewBox="0 0 24 24"
      [attr.width]="size()"
      [attr.height]="size()"
      fill="none"
      stroke="currentColor"
      stroke-width="1.75"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      @for (d of paths(); track $index) {
        <path [attr.d]="d" />
      }
    </svg>
  `,
  styles: ':host { display: inline-flex; flex: none; line-height: 0; }',
})
export class PpIcon {
  readonly name = input.required<PpIconName>();
  readonly size = input(20);

  protected readonly paths = computed(() => PATHS[this.name()]);
}
