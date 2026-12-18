import { Component, input, output } from '@angular/core';
import { NzPaginationComponent } from 'ng-zorro-antd/pagination';

/** Pagination for separately fetched pages, where the API supplies the total row count. */
@Component({
  selector: 'app-table-pagination',
  imports: [NzPaginationComponent],
  styles: ':host { display: flex; justify-content: end; }',
  template: `
    <nz-pagination
      [nzPageIndex]="page()"
      [nzPageSize]="pageSize()"
      [nzTotal]="total()"
      [nzDisabled]="disabled()"
      (nzPageIndexChange)="pageChange.emit($event)"
    />
  `,
})
export class TablePagination {
  readonly page = input.required<number>();
  readonly pageSize = input.required<number>();
  readonly total = input.required<number>();
  readonly disabled = input(false);
  readonly pageChange = output<number>();
}
