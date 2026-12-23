import { Directive } from '@angular/core';

/**
 * A reader's link (PP7.4a), on the browser's own `<a>` with a plain `href` (rendering.md: never `routerLink`). Always
 * underlined: its color alone is under 3:1 against the words around it (WCAG 1.4.1, PP7.4).
 */
@Directive({
  selector: 'a[pprLink]',
  host: { class: 'ppr-link' },
})
export class PprLink {}

/** A category or tag as a small link (PP7.4a): `<a pprChip href="/category/pies">Pies</a>`. */
@Directive({
  selector: 'a[pprChip]',
  host: { class: 'ppr-chip' },
})
export class PprChip {}
