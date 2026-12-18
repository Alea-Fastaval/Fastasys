import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  computed,
  contentChild,
  Directive,
  ElementRef,
  TemplateRef,
  afterEveryRender,
  booleanAttribute,
  inject,
  model,
  signal,
  input,
  contentChildren,
} from '@angular/core';
import {
  NzCellAlignDirective,
  NzTableComponent,
  NzTableSortOrder,
  NzTbodyComponent,
  NzThAddOnComponent,
  NzTheadComponent,
} from 'ng-zorro-antd/table';

export type TableFilterValue = string | number | boolean;

export interface TableColumn<T> {
  readonly key: string;
  readonly title: string;
  readonly align?: 'left' | 'center' | 'right';
  readonly width?: string;
  /** Compare two rows in ascending order. The table reverses the result for descending order. */
  readonly sort?: (left: T, right: T) => number;
  readonly filter?: {
    readonly options: readonly { readonly label: string; readonly value: TableFilterValue }[];
    readonly matches: (row: T, option: TableFilterValue) => boolean;
    readonly multiple?: boolean;
  };
}

type SortDirection = 'ascend' | 'descend';

@Component({
  selector: 'app-table',
  exportAs: 'fastasysTable',
  imports: [
    NgTemplateOutlet,
    NzCellAlignDirective,
    NzTableComponent,
    NzTbodyComponent,
    NzThAddOnComponent,
    NzTheadComponent,
  ],
  styles: `
    :host {
      display: block;
    }
    .sort-rank {
      margin-inline-start: 0.4em;
      font-size: 0.85em;
      font-variant-numeric: tabular-nums;
    }
  `,
  template: `
    <nz-table
      [nzData]="data()"
      (nzCurrentPageDataChange)="page.set($event)"
      [nzSize]="size()"
      [nzPageSize]="pageSize()"
      (nzPageSizeChange)="pageSize.set($event)"
      [nzPageSizeOptions]="pageSizeOptions()"
      [nzShowSizeChanger]="useFrontPagination() || total() !== null"
      [nzTotal]="total() ?? data().length"
      [nzPageIndex]="pageIndex()"
      (nzPageIndexChange)="pageIndex.set($event)"
      [nzNoResult]="noResult()"
      [nzTableLayout]="tableLayout()"
      [nzFrontPagination]="useFrontPagination()"
      [nzShowPagination]="showPagination()"
      [nzTemplateMode]="templateMode()"
      [nzLoading]="loading()"
      [class.fs-table-unstriped]="disableStripedRows()"
    >
      @if (columnHeaders().length) {
        <thead>
          <tr>
            @for (column of columnHeaders(); track column.key) {
              @let rank = sortRank(column.key);
              <th
                scope="col"
                [attr.tabindex]="column.sort ? 0 : null"
                [attr.aria-sort]="ariaSort(column.key)"
                [nzAlign]="column.align ?? null"
                [style.width]="column.width ?? null"
                [nzColumnKey]="column.key"
                [nzShowSort]="!!column.sort"
                [nzSortFn]="column.sort ?? null"
                [nzSortPriority]="multipleSort() ? (rank ? 1 - rank : true) : false"
                [nzShowFilter]="column.filters.length > 0"
                [nzFilters]="column.filters"
                [nzFilterFn]="column.filterRows"
                [nzFilterMultiple]="column.filter?.multiple ?? true"
                (nzSortOrderChange)="setSortOrder(column.key, $event)"
                (nzFilterChange)="pageIndex.set(1)"
                (keydown.enter)="activateSort($event, !!column.sort)"
                (keydown.space)="activateSort($event, !!column.sort)"
              >
                {{ column.title }}
                @if (multipleSort() && rank) {
                  <span class="sort-rank" aria-hidden="true">{{ rank }}</span>
                }
              </th>
            }
          </tr>
        </thead>
      } @else if (head(); as header) {
        <thead class="ant-table-thead">
          <ng-container [ngTemplateOutlet]="header" />
        </thead>
      }
      @for (body of bodies(); track body) {
        <tbody>
          <ng-container [ngTemplateOutlet]="body" />
        </tbody>
      } @empty {
        <tbody></tbody>
      }
    </nz-table>
  `,
})
export class Table<T> {
  readonly data = input<readonly T[]>([]);
  readonly columns = input<readonly TableColumn<T>[]>([]);
  readonly multipleSort = input(false, { transform: booleanAttribute });
  readonly size = input<'middle' | 'small' | 'default'>('default');
  readonly pageSize = model(10);
  readonly pageIndex = model(1);
  /** Total before paging, supplied for data fetched one page at a time. */
  readonly total = input<number | null>(null);
  readonly pageSizeOptions = input<number[]>([10, 20, 25, 50, 100]);
  readonly noResult = input<string | TemplateRef<unknown>>();
  readonly tableLayout = input<'auto' | 'fixed'>('auto');
  readonly frontPagination = input(true, { transform: booleanAttribute });
  readonly showPagination = input(true, { transform: booleanAttribute });
  readonly templateMode = input(false, { transform: booleanAttribute });
  readonly loading = input(false, { transform: booleanAttribute });
  readonly disableStripedRows = input(false, { transform: booleanAttribute });

  protected readonly head = contentChild('tableHead', { read: TemplateRef });
  protected readonly bodies = contentChildren('tableBody', { read: TemplateRef });

  protected readonly page = signal<readonly T[]>([]);
  // Standard projected headers keep their existing paging behavior. For managed headers,
  // NG-ZORRO must emit the whole sorted/filtered result when pagination is hidden.
  protected readonly useFrontPagination = computed(
    () => this.frontPagination() && (this.columns().length === 0 || this.showPagination()),
  );
  protected readonly columnHeaders = computed(() =>
    this.columns().map(column => {
      const filter = column.filter;
      return {
        ...column,
        filters: filter?.options.map(option => ({ text: option.label, value: option.value })) ?? [],
        filterRows: filter
          ? (value: unknown, row: T) =>
              (Array.isArray(value) ? value : [value]).some(
                option =>
                  (typeof option === 'string' || typeof option === 'number' || typeof option === 'boolean') &&
                  filter.matches(row, option),
              )
          : null,
      };
    }),
  );
  private readonly sortedColumns = signal<readonly { key: string; order: SortDirection }[]>([]);
  private readonly activeSort = computed(() => {
    const keys = new Set(
      this.columns()
        .filter(column => column.sort)
        .map(column => column.key),
    );
    return this.sortedColumns().filter(column => keys.has(column.key));
  });

  protected sortRank(key: string): number {
    return this.activeSort().findIndex(column => column.key === key) + 1;
  }

  protected ariaSort(key: string): 'ascending' | 'descending' | null {
    const primary = this.activeSort()[0];
    if (primary?.key !== key) return null;
    return primary.order === 'ascend' ? 'ascending' : 'descending';
  }

  protected setSortOrder(key: string, order: NzTableSortOrder): void {
    this.sortedColumns.update(columns => {
      const current = columns.findIndex(column => column.key === key);
      if (order !== 'ascend' && order !== 'descend') return columns.filter(column => column.key !== key);
      if (current < 0) return [...columns, { key, order }];
      return columns.map((column, index) => (index === current ? { key, order } : column));
    });
    this.pageIndex.set(1);
  }

  protected activateSort(event: Event, sortable: boolean): void {
    if (!sortable || event.target !== event.currentTarget) return;
    event.preventDefault();
    (event.currentTarget as HTMLElement).click();
  }

  constructor() {
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    afterEveryRender(() => {
      const placeholder = host.querySelector<HTMLTableCellElement>('.ant-table-placeholder > td');
      const header = placeholder?.closest('table')?.tHead;
      if (!placeholder || !header) return;
      const columns = Math.max(
        1,
        ...Array.from(header.rows, row => Array.from(row.cells).reduce((total, cell) => total + cell.colSpan, 0)),
      );
      if (placeholder.colSpan !== columns) placeholder.colSpan = columns;
    });
  }

  public get displayedRows(): readonly T[] {
    return this.columns().length > 0 || (this.frontPagination() && this.showPagination()) ? this.page() : this.data();
  }
}

@Directive({
  selector: 'th[appCellAlign], td[appCellAlign]',
  hostDirectives: [{ directive: NzCellAlignDirective, inputs: ['nzAlign: align'] }],
})
// eslint-disable-next-line @typescript-eslint/no-extraneous-class -- Aliases provided by Angular composition.
export class CellAlignment {}
