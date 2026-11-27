import { DOCUMENT } from '@angular/common';
import { DestroyRef, inject, Signal, signal } from '@angular/core';

/**
 * Whether a media query matches now, kept up to date as the window changes (a phone turned on its side, a window
 * resized). For the few places where the width decides what is drawn and not only how: CSS decides everything else.
 * Where the document has no view that can answer (a server render, a test's document), it says `fallback`. Call it in
 * an injection context; it stops listening when that context is destroyed.
 */
export function mediaQuery(query: string, fallback: boolean): Signal<boolean> {
  const view = inject(DOCUMENT).defaultView;
  if (typeof view?.matchMedia !== 'function') {
    return signal(fallback).asReadonly();
  }
  const list = view.matchMedia(query);
  const matches = signal(list.matches);
  const changed = (event: MediaQueryListEvent) => matches.set(event.matches);
  list.addEventListener('change', changed);
  inject(DestroyRef).onDestroy(() => list.removeEventListener('change', changed));
  return matches.asReadonly();
}
