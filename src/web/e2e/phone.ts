import { Page } from '@playwright/test';

/*
 * What a phone owes every admin screen (frontend.md "Everywhere"): run under `PHONE` below, a narrow touch screen in
 * Chromium's device emulation. Not a test file, so each suite brings its own network stand-in and asks this of its own
 * screens.
 */

/** A small phone held upright, with a finger for a pointer: `pointer: coarse` and `hover: none` match. */
export const PHONE = {
  viewport: { width: 320, height: 640 },
  hasTouch: true,
  isMobile: true,
} as const;

/** The least width and height of anything pressed by touch (WCAG 2.5.5), in CSS pixels. */
const TARGET = 44;

/**
 * Everything on the page a phone would get wrong, as plain lines, so a failing assertion names each one:
 * - the page scrolls sideways, or is wider than the screen, so a phone zooms it out to fit (Chromium widens the layout
 *   viewport rather than scroll, so both are asked);
 * - a control is smaller than 44 by 44. A link inside a sentence is excused (2.5.5's inline exception), and a box or
 *   radio is measured by the label it sits in, which is what a finger presses.
 */
export async function phoneProblems(page: Page): Promise<string[]> {
  return page.evaluate((target) => {
    const problems: string[] = [];
    const root = document.documentElement;
    if (window.innerWidth > root.clientWidth || root.scrollWidth > root.clientWidth) {
      problems.push(`page is ${root.scrollWidth} px wide on a ${root.clientWidth} px screen`);
    }
    const name = (element: Element) =>
      `${element.tagName.toLowerCase()} "${(
        element.getAttribute('aria-label') ??
        element.textContent ??
        ''
      )
        .trim()
        .replace(/\s+/g, ' ')
        .slice(0, 40)}"`;
    const shown = (element: Element) => {
      const box = element.getBoundingClientRect();
      const style = getComputedStyle(element);
      return box.width > 1 && box.height > 1 && style.visibility !== 'hidden';
    };
    const controls = document.querySelectorAll(
      'a[href], button, input, select, textarea, summary, [role="tab"]',
    );
    for (const control of Array.from(controls)) {
      // The skip link waits off screen until it is focused; the post's own words are not a control.
      if (control.matches('.skip, [contenteditable] *')) {
        continue;
      }
      if (control.matches('a') && getComputedStyle(control).display === 'inline') {
        continue;
      }
      // A chip's box is hidden inside its label, so the label is measured, shown or not. A link stretched over its row
      // or card by an `::after` box is pressed anywhere in that row, so the row is measured.
      const stretched = getComputedStyle(control, '::after');
      let pressed: Element | null = control;
      if (control.matches('input[type="checkbox"], input[type="radio"]')) {
        pressed = control.closest('label');
      } else if (stretched.content !== 'none' && stretched.position === 'absolute') {
        pressed = control.parentElement;
        while (pressed && getComputedStyle(pressed).position === 'static') {
          pressed = pressed.parentElement;
        }
      }
      if (!pressed || !shown(pressed)) {
        continue;
      }
      const box = pressed.getBoundingClientRect();
      if (box.width < target - 0.5 || box.height < target - 0.5) {
        problems.push(`${name(pressed)} is ${Math.round(box.width)} by ${Math.round(box.height)}`);
      }
    }
    return [...new Set(problems)];
  }, TARGET);
}
