import { ChangeDetectorRef, Directive, Input, OnChanges, SimpleChanges, booleanAttribute, inject } from '@angular/core';
import { NzCellAlignDirective, NzTableComponent } from 'ng-zorro-antd/table';
import { forwardInputChanges } from '../zorro/apply-inputs';

@Directive({
  selector: 'nz-table[appTable]',
  exportAs: 'fastasysTable',
})
export class TableControls<T> implements OnChanges {
  private readonly table = inject<NzTableComponent<T>>(NzTableComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() data?: readonly T[];
  @Input() size?: NzTableComponent<T>['nzSize'];
  @Input() pageSize?: number;
  @Input() noResult?: NzTableComponent<T>['nzNoResult'];
  @Input() tableLayout?: NzTableComponent<T>['nzTableLayout'];
  @Input({ transform: booleanAttribute }) frontPagination?: boolean;
  @Input({ transform: booleanAttribute }) showPagination?: boolean;
  @Input({ transform: booleanAttribute }) templateMode?: boolean;
  @Input({ transform: booleanAttribute }) loading?: boolean;

  public get displayedRows(): readonly T[] {
    return this.table.data;
  }

  ngOnChanges(changes: SimpleChanges): void {
    forwardInputChanges(
      changes,
      {
        data: 'nzData',
        size: 'nzSize',
        pageSize: 'nzPageSize',
        noResult: 'nzNoResult',
        tableLayout: 'nzTableLayout',
        frontPagination: 'nzFrontPagination',
        showPagination: 'nzShowPagination',
        templateMode: 'nzTemplateMode',
        loading: 'nzLoading',
      },
      mapped => {
        // The vendor’s initial page-size emission precedes this directive hook.
        // Apply the bound values as one batch before notifying its data service.
        if (mapped['nzData']) this.table.nzData = this.data ?? [];
        if (mapped['nzSize'] && this.size !== undefined) this.table.nzSize = this.size;
        if (mapped['nzPageSize'] && this.pageSize !== undefined) this.table.nzPageSize = this.pageSize;
        if (mapped['nzNoResult']) this.table.nzNoResult = this.noResult;
        if (mapped['nzTableLayout'] && this.tableLayout !== undefined) this.table.nzTableLayout = this.tableLayout;
        if (mapped['nzFrontPagination'] && this.frontPagination !== undefined)
          this.table.nzFrontPagination = this.frontPagination;
        if (mapped['nzShowPagination'] && this.showPagination !== undefined)
          this.table.nzShowPagination = this.showPagination;
        if (mapped['nzTemplateMode'] && this.templateMode !== undefined) this.table.nzTemplateMode = this.templateMode;
        if (mapped['nzLoading'] && this.loading !== undefined) this.table.nzLoading = this.loading;
        this.table.ngOnChanges(mapped);
      },
    );
    this.cdr.markForCheck();
  }
}

@Directive({
  selector: 'th[appCellAlign], td[appCellAlign]',
  hostDirectives: [{ directive: NzCellAlignDirective, inputs: ['nzAlign: align'] }],
})
// eslint-disable-next-line @typescript-eslint/no-extraneous-class -- Aliases provided by Angular composition.
export class CellAlignment {}
