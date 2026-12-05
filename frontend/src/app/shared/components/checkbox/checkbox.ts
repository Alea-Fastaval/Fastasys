import { Component, EventEmitter, Input, Output } from '@angular/core';
import { NzCheckboxModule } from 'ng-zorro-antd/checkbox';

@Component({
  selector: 'app-checkbox',
  imports: [NzCheckboxModule],
  template: `
    <label
      nz-checkbox
      [nzName]="name"
      [nzDisabled]="disabled"
      [nzChecked]="checked"
      (nzCheckedChange)="checkedChange.emit($event)"
    >
      <ng-content />
    </label>
  `,
})
export class Checkbox {
  @Input() checked = false;
  @Input() disabled = false;
  @Input() name: string | null = null;
  @Output() readonly checkedChange = new EventEmitter<boolean>();
}
