import { Directive, booleanAttribute, input } from '@angular/core';

@Directive({
  selector: 'table[disableStripedRows]',
  host: { '[class.fs-table-unstriped]': 'disableStripedRows()' },
})
export class DisableStripedRows {
  readonly disableStripedRows = input(false, { transform: booleanAttribute });
}
