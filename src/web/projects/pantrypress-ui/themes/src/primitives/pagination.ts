import {
  ChangeDetectionStrategy,
  Component,
  computed,
  input,
  ViewEncapsulation,
} from '@angular/core';

/** Where a list of posts stands (page data's `Pagination`, PP7.2b). */
export interface PprPaginationData {
  readonly page: number;
  readonly pageCount: number;
  readonly previous: string | null;
  readonly next: string | null;
}

/**
 * Newer and older pages of a list (PP7.4a): plain links with `rel`, and where the reader is in words. A list of one
 * page shows nothing. The words are the site's (English by default); `{page}` and `{count}` are filled in. "Newer"
 * and "older" fit a list by date; a list sorted otherwise (top rated, search) passes words of its own. Numbered page
 * links are PP8.3's.
 */
@Component({
  selector: 'ppr-pagination',
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  host: { class: 'ppr-pagination' },
  template: `
    @if (pagination().pageCount > 1) {
      <nav class="ppr-pagination__nav" [attr.aria-label]="label()">
        <ul class="ppr-pagination__list">
          @if (pagination().previous; as previous) {
            <li class="ppr-pagination__previous">
              <a class="ppr-link" rel="prev" [href]="previous">{{ previousLabel() }}</a>
            </li>
          }
          <li class="ppr-pagination__status">{{ status() }}</li>
          @if (pagination().next; as next) {
            <li class="ppr-pagination__next">
              <a class="ppr-link" rel="next" [href]="next">{{ nextLabel() }}</a>
            </li>
          }
        </ul>
      </nav>
    }
  `,
})
export class PprPagination {
  readonly pagination = input.required<PprPaginationData>();
  readonly label = input('More posts');
  readonly previousLabel = input('Newer posts');
  readonly nextLabel = input('Older posts');
  readonly statusLabel = input('Page {page} of {count}');

  protected readonly status = computed(() =>
    this.statusLabel()
      .replace('{page}', String(this.pagination().page))
      .replace('{count}', String(this.pagination().pageCount)),
  );
}
