import { Directive, Input, booleanAttribute } from '@angular/core';

@Directive({
  selector: 'nz-table[appStripedRows]',
  host: { '[class.fs-table-striped]': 'appStripedRows' },
})
export class StripedRows {
  @Input({ transform: booleanAttribute }) appStripedRows = false;
}
