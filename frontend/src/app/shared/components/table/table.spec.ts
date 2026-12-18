import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { NzPaginationComponent } from 'ng-zorro-antd/pagination';
import { assert, expect, it, vi } from 'vitest';
import { Table } from './table';

@Component({
  imports: [Table],
  template: `
    <app-table
      #table="fastasysTable"
      [data]="rows()"
      [pageSize]="2"
      [pageSizeOptions]="[2, 3]"
      [frontPagination]="paginate()"
      [showPagination]="paginate()"
      size="small"
      noResult="No items"
    >
      <ng-template #tableHead
        ><tr>
          <th>Title</th>
          <th>Count</th>
        </tr></ng-template
      >
      <ng-template #tableBody>
        @for (row of table.displayedRows; track row) {
          <tr>
            <td>{{ row }}</td>
          </tr>
        }
      </ng-template>
    </app-table>
  `,
})
class FastasysTableHost {
  readonly rows = signal(['First', 'Second', 'Third']);
  readonly paginate = signal(true);
}

it('keeps current-page rows, pagination and empty-state text connected to the public inputs', async () => {
  const fixture = TestBed.createComponent(FastasysTableHost);
  const root = fixture.nativeElement as HTMLElement;
  const refresh = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const rows = () => [...root.querySelectorAll('tbody td')].map(cell => cell.textContent?.trim());
  await vi.waitFor(async () => {
    await refresh();
    expect(rows()).toEqual(['First', 'Second']);
  });

  const next = root.querySelector<HTMLButtonElement>('.ant-pagination-next button');
  assert(next);
  next.click();
  await vi.waitFor(async () => {
    await refresh();
    expect(rows()).toEqual(['Third']);
  });

  fixture.componentInstance.rows.set(['First', 'Second', 'Updated third']);
  await vi.waitFor(async () => {
    await refresh();
    expect(rows()).toEqual(['Updated third']);
  });

  const previous = root.querySelector<HTMLButtonElement>('.ant-pagination-prev button');
  assert(previous);
  previous.click();
  await vi.waitFor(async () => {
    await refresh();
    expect(rows()).toEqual(['First', 'Second']);
  });

  const pageTwo = root.querySelector<HTMLElement>('.ant-pagination-item[title="2"]');
  assert(pageTwo);
  pageTwo.click();
  await vi.waitFor(async () => {
    await refresh();
    expect(rows()).toEqual(['Updated third']);
  });

  const pagination = fixture.debugElement.query(By.directive(NzPaginationComponent));
  expect(pagination.componentInstance.nzShowSizeChanger).toBe(true);
  pagination.componentInstance.nzPageSizeChange.emit(3);
  pagination.componentInstance.nzPageIndexChange.emit(1);
  await vi.waitFor(async () => {
    await refresh();
    expect(rows()).toEqual(['First', 'Second', 'Updated third']);
  });

  fixture.componentInstance.paginate.set(false);
  await vi.waitFor(async () => {
    await refresh();
    expect(rows()).toEqual(['First', 'Second', 'Updated third']);
  });
  expect(root.querySelector('.ant-pagination-next')).toBeNull();

  fixture.componentInstance.rows.set([]);
  await vi.waitFor(async () => {
    await refresh();
    expect(root.textContent).toContain('No items');
    expect(root.querySelector<HTMLTableCellElement>('.ant-table-placeholder > td')?.colSpan).toBe(2);
  });
});
