import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { NzTableModule } from 'ng-zorro-antd/table';
import { assert, expect, it, vi } from 'vitest';
import { TableControls } from './table-controls';

@Component({
  imports: [NzTableModule, TableControls],
  template: `
    <nz-table
      appTable
      #table="fastasysTable"
      [data]="rows()"
      [pageSize]="2"
      [frontPagination]="paginate()"
      [showPagination]="paginate()"
      size="small"
      noResult="No items"
    >
      <tbody>
        @for (row of table.displayedRows; track row) {
          <tr>
            <td>{{ row }}</td>
          </tr>
        }
      </tbody>
    </nz-table>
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

  fixture.componentInstance.paginate.set(false);
  await vi.waitFor(async () => {
    await refresh();
    expect(rows()).toEqual(['First', 'Second', 'Third']);
  });
  expect(root.querySelector('.ant-pagination-next')).toBeNull();

  fixture.componentInstance.rows.set([]);
  await vi.waitFor(async () => {
    await refresh();
    expect(root.textContent).toContain('No items');
  });
});
