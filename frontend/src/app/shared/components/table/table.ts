import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  ContentChild,
  ContentChildren,
  Directive,
  ElementRef,
  Input,
  QueryList,
  TemplateRef,
  afterEveryRender,
  booleanAttribute,
  inject,
  signal,
} from '@angular/core';
import { NzCellAlignDirective, NzTableComponent, NzTbodyComponent } from 'ng-zorro-antd/table';

@Component({
  selector: 'app-table',
  exportAs: 'fastasysTable',
  imports: [NgTemplateOutlet, NzTableComponent, NzTbodyComponent],
  styles: ':host { display: block; }',
  template: `
    <nz-table
      [nzData]="data"
      (nzCurrentPageDataChange)="page.set($event)"
      [nzSize]="size"
      [nzPageSize]="pageSize"
      [nzNoResult]="noResult"
      [nzTableLayout]="tableLayout"
      [nzFrontPagination]="frontPagination"
      [nzShowPagination]="showPagination"
      [nzTemplateMode]="templateMode"
      [nzLoading]="loading"
      [class.fs-table-unstriped]="disableStripedRows"
    >
      @if (head) {
        <thead class="ant-table-thead">
          <ng-container [ngTemplateOutlet]="head" />
        </thead>
      }
      @for (body of bodies; track body) {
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
  @Input() data: readonly T[] = [];
  @Input() size: 'middle' | 'small' | 'default' = 'default';
  @Input() pageSize = 10;
  @Input() noResult?: string | TemplateRef<unknown>;
  @Input() tableLayout: 'auto' | 'fixed' = 'auto';
  @Input({ transform: booleanAttribute }) frontPagination = true;
  @Input({ transform: booleanAttribute }) showPagination = true;
  @Input({ transform: booleanAttribute }) templateMode = false;
  @Input({ transform: booleanAttribute }) loading = false;
  @Input({ transform: booleanAttribute }) disableStripedRows = false;

  @ContentChild('tableHead', { read: TemplateRef }) protected head?: TemplateRef<unknown>;
  @ContentChildren('tableBody', { read: TemplateRef }) protected bodies?: QueryList<TemplateRef<unknown>>;

  protected readonly page = signal<readonly T[]>([]);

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
    return this.frontPagination && this.showPagination ? this.page() : this.data;
  }
}

@Directive({
  selector: 'th[appCellAlign], td[appCellAlign]',
  hostDirectives: [{ directive: NzCellAlignDirective, inputs: ['nzAlign: align'] }],
})
// eslint-disable-next-line @typescript-eslint/no-extraneous-class -- Aliases provided by Angular composition.
export class CellAlignment {}
