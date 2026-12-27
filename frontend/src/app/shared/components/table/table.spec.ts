import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { NzPaginationComponent } from 'ng-zorro-antd/pagination';
import { assert, expect, it, vi } from 'vitest';
import { fastasysIcons } from '../icons';
import { Table, type TableColumn } from './table';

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

interface Row {
  name: string;
  group: string;
  quantity: number;
}

const rows: readonly Row[] = [
  { name: 'Zoe', group: 'B', quantity: 2 },
  { name: 'Alice', group: 'A', quantity: 2 },
  { name: 'Bob', group: 'A', quantity: 1 },
  { name: 'Nora', group: 'B', quantity: 1 },
  { name: 'Ava', group: 'A', quantity: 3 },
];

@Component({
  imports: [Table],
  template: `
    <app-table
      #table="fastasysTable"
      [data]="rows()"
      [columns]="columns"
      [multipleSort]="multipleSort()"
      [showPagination]="paginate()"
      [pageSize]="2"
      noResult="No items"
    >
      <ng-template #tableBody>
        @for (row of table.displayedRows; track row.name) {
          <tr>
            <td>{{ row.name }}</td>
            <td>{{ row.group }}</td>
            <td>{{ row.quantity }}</td>
          </tr>
        }
      </ng-template>
    </app-table>
  `,
})
class TableColumnControlsHost {
  readonly rows = signal(rows);
  readonly paginate = signal(false);
  readonly multipleSort = signal(false);
  readonly columns: readonly TableColumn<Row>[] = [
    { key: 'name', title: 'Name', sort: (left, right) => left.name.localeCompare(right.name) },
    {
      key: 'group',
      title: 'Group',
      sort: (left, right) => left.group.localeCompare(right.group),
      filter: {
        options: [
          { label: 'Group A', value: 'A' },
          { label: 'Group B', value: 'B' },
        ],
        matches: (row, option) => row.group === option,
      },
    },
    {
      key: 'quantity',
      title: 'Quantity',
      sort: (left, right) => left.quantity - right.quantity,
      filter: {
        options: [
          { label: 'One item', value: 1 },
          { label: 'Two items', value: 2 },
        ],
        matches: (row, option) => row.quantity === option,
        multiple: false,
      },
    },
  ];
}

function setup() {
  TestBed.configureTestingModule({ providers: [fastasysIcons] });
  const fixture = TestBed.createComponent(TableColumnControlsHost);
  const root = fixture.nativeElement as HTMLElement;
  const refresh = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const names = async (expected: readonly string[]) =>
    vi.waitFor(async () => {
      await refresh();
      expect(
        [...root.querySelectorAll('tbody tr:not(.ant-table-placeholder) > td:first-child')].map(cell =>
          cell.textContent.trim(),
        ),
      ).toEqual(expected);
    });
  const header = (index: number) => {
    const cell = root.querySelectorAll<HTMLTableCellElement>('thead th[scope="col"]')[index];
    assert(cell);
    return cell;
  };
  const filter = async (column: number, labels: readonly string[], reset = false) => {
    const trigger = header(column).querySelector<HTMLElement>('.ant-table-filter-trigger');
    assert(trigger);
    trigger.click();
    const menu = await vi.waitFor(async () => {
      await refresh();
      expect(trigger.classList.contains('ant-table-filter-open'), `column ${column} filter should open`).toBe(true);
      const heading = fixture.componentInstance.columns[column].filter?.options[0]?.label;
      const overlays = [...document.querySelectorAll<HTMLElement>('.ant-table-filter-dropdown')];
      const overlay = overlays.find(item =>
        [...item.querySelectorAll('.ant-dropdown-menu-item')].some(option => option.textContent.trim() === heading),
      );
      assert(overlay);
      return overlay;
    });
    for (const label of labels) {
      const option = Array.from(menu.querySelectorAll<HTMLElement>('.ant-dropdown-menu-item')).find(
        item => item.textContent.trim() === label,
      );
      assert(option);
      option.click();
      await refresh();
    }
    const action = menu.querySelectorAll<HTMLButtonElement>('.ant-table-filter-dropdown-btns button')[reset ? 0 : 1];
    assert(action);
    action.click();
    await vi.waitFor(async () => {
      await refresh();
      expect(trigger.classList.contains('ant-table-filter-open')).toBe(false);
      expect(menu.isConnected).toBe(false);
    });
  };
  return { fixture, root, names, header, filter };
}

it('uses the native sort controls for ascending, descending and off, including keyboard activation', async () => {
  const { header, names } = setup();
  await names(['Zoe', 'Alice', 'Bob', 'Nora', 'Ava']);

  const name = header(0);
  expect(name.querySelectorAll('.ant-table-column-sorters svg')).toHaveLength(2);
  name.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
  await names(['Alice', 'Ava', 'Bob', 'Nora', 'Zoe']);
  expect(name.getAttribute('aria-sort')).toBe('ascending');

  name.click();
  await names(['Zoe', 'Nora', 'Bob', 'Ava', 'Alice']);
  expect(name.getAttribute('aria-sort')).toBe('descending');

  name.click();
  await names(['Zoe', 'Alice', 'Bob', 'Nora', 'Ava']);
  expect(name.hasAttribute('aria-sort')).toBe(false);

  name.click();
  header(2).click();
  await names(['Bob', 'Nora', 'Zoe', 'Alice', 'Ava']);
  expect(name.hasAttribute('aria-sort')).toBe(false);
  expect(header(2).getAttribute('aria-sort')).toBe('ascending');
});

it('uses selection order as multi-sort priority and leaves a remaining sort active when clearing another', async () => {
  const { fixture, header, names } = setup();
  fixture.componentInstance.multipleSort.set(true);
  await names(['Zoe', 'Alice', 'Bob', 'Nora', 'Ava']);

  // Activate Group before Quantity although they are independent columns with ties.
  header(1).click();
  header(2).click();
  await names(['Bob', 'Alice', 'Ava', 'Nora', 'Zoe']);
  expect(header(1).querySelector('.sort-rank')?.textContent.trim()).toBe('1');
  expect(header(2).querySelector('.sort-rank')?.textContent.trim()).toBe('2');

  header(2).click();
  await names(['Ava', 'Alice', 'Bob', 'Zoe', 'Nora']);
  header(1).click();
  header(1).click();
  await names(['Ava', 'Zoe', 'Alice', 'Bob', 'Nora']);
  expect(header(2).querySelector('.sort-rank')?.textContent.trim()).toBe('1');

  header(1).click();
  await names(['Ava', 'Alice', 'Zoe', 'Bob', 'Nora']);
  expect(header(1).querySelector('.sort-rank')?.textContent.trim()).toBe('2');
});

it('combines column filters and sorting, resets pagination after filtering and exposes the empty state', async () => {
  const { fixture, root, names, header, filter } = setup();
  fixture.componentInstance.paginate.set(true);
  await names(['Zoe', 'Alice']);

  root.querySelector<HTMLButtonElement>('.ant-pagination-next button')?.click();
  await names(['Bob', 'Nora']);
  expect(header(1).querySelector('.ant-table-filter-trigger svg')).not.toBeNull();

  await filter(1, ['Group B']);
  await names(['Zoe', 'Nora']);
  expect(header(1).hasAttribute('aria-sort')).toBe(false);

  header(2).click();
  await names(['Nora', 'Zoe']);
  await filter(2, ['One item']);
  await names(['Nora']);

  fixture.componentInstance.rows.set(rows.filter(row => row.name !== 'Nora'));
  await names([]);
  expect(root.querySelector('.ant-table-placeholder')?.textContent).toContain('No items');

  await filter(2, [], true);
  await names(['Zoe']);
  await filter(1, [], true);
  await names(['Bob', 'Zoe']);
});
