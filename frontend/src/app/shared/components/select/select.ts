import { Component, EventEmitter, Input, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NzSelectModule } from 'ng-zorro-antd/select';

export interface SelectOption<T> {
  value: T;
  label: string;
}

@Component({
  selector: 'app-select',
  imports: [FormsModule, NzSelectModule],
  template: `
    <nz-select
      [nzId]="inputId"
      [nzDisabled]="disabled"
      [ngModel]="value"
      (ngModelChange)="valueChange.emit($event)"
      [ngModelOptions]="{ standalone: true }"
    >
      @for (option of options; track option.value) {
        <nz-option [nzValue]="option.value" [nzLabel]="option.label" />
      }
    </nz-select>
  `,
  styles: `
    :host,
    nz-select {
      display: inline-block;
    }

    nz-select {
      width: 100%;
    }
  `,
})
export class Select<T> {
  @Input({ required: true }) options: readonly SelectOption<T>[] = [];
  @Input() value: T | null = null;
  @Input({ required: true }) inputId!: string;
  @Input() disabled = false;
  @Output() readonly valueChange = new EventEmitter<T | null>();
}
