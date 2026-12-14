import { Directive, Input, booleanAttribute } from '@angular/core';

@Directive({
  selector: 'nz-table[disableStripedRows], table[disableStripedRows]',
  host: { '[class.fs-table-unstriped]': 'disableStripedRows' },
})
export class DisableStripedRows {
  @Input({ transform: booleanAttribute }) disableStripedRows = false;
}
