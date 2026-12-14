import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  ContentChildren,
  Directive,
  OnChanges,
  QueryList,
  TemplateRef,
  booleanAttribute,
  forwardRef,
  inject,
  input,
} from '@angular/core';
import { ControlValueAccessor, FormControl, NG_VALUE_ACCESSOR, ReactiveFormsModule } from '@angular/forms';
import { NativeDateAdapter, NzDateAdapter } from 'ng-zorro-antd/core/time';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NzDatePickerModule } from 'ng-zorro-antd/date-picker';
import { NZ_DATE_CONFIG } from 'ng-zorro-antd/i18n';
import { NzRadioModule } from 'ng-zorro-antd/radio';
import { NzTimePickerModule } from 'ng-zorro-antd/time-picker';

@Directive()
abstract class FieldValue<T> implements ControlValueAccessor, OnChanges {
  protected readonly control = new FormControl<T | null>(null);
  private formDisabled = false;
  readonly disabled = input(false, { transform: booleanAttribute });

  public ngOnChanges(): void {
    this.updateDisabled();
  }

  protected touched: () => void = () => undefined;

  public writeValue(value: T | null): void {
    this.control.setValue(value, { emitEvent: false });
  }

  public registerOnChange(callback: (value: T | null) => void): void {
    this.changed = callback;
  }

  public registerOnTouched(callback: () => void): void {
    this.touched = callback;
  }

  public setDisabledState(disabled: boolean): void {
    this.formDisabled = disabled;
    this.updateDisabled();
  }

  private changed: (value: T | null) => void = () => undefined;

  constructor() {
    this.control.valueChanges.pipe(takeUntilDestroyed()).subscribe(value => this.changed(value));
  }

  private updateDisabled(): void {
    if (this.formDisabled || this.disabled()) this.control.disable({ emitEvent: false });
    else this.control.enable({ emitEvent: false });
  }
}

@Directive({ selector: 'ng-template[radioChoice]' })
export class RadioChoice<T> {
  readonly value = input.required<T>();
  readonly content = inject<TemplateRef<unknown>>(TemplateRef);
}

@Component({
  selector: 'app-radio-group',
  imports: [ReactiveFormsModule, NgTemplateOutlet, NzRadioModule],
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => RadioGroup), multi: true }],
  template: `
    <nz-radio-group [nzName]="name() ?? null" [formControl]="control" (focusout)="touched()">
      @for (choice of choices; track choice) {
        @if (appearance() === 'button') {
          <label nz-radio-button [nzValue]="choice.value()">
            <ng-container [ngTemplateOutlet]="choice.content" />
          </label>
        } @else {
          <label nz-radio [nzValue]="choice.value()">
            <ng-container [ngTemplateOutlet]="choice.content" />
          </label>
        }
      }
    </nz-radio-group>
  `,
})
export class RadioGroup extends FieldValue<unknown> {
  readonly name = input<string>();
  readonly appearance = input<'button' | 'radio'>('radio');
  @ContentChildren(RadioChoice, { descendants: true }) protected choices?: QueryList<RadioChoice<unknown>>;
}

@Component({
  selector: 'app-date-picker',
  imports: [ReactiveFormsModule, NzDatePickerModule],
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => DatePicker), multi: true },
    { provide: NzDateAdapter, useClass: NativeDateAdapter },
    { provide: NZ_DATE_CONFIG, useValue: { firstDayOfWeek: 1 } },
  ],
  styles: ':host { display: inline-block; } nz-date-picker { width: 100%; }',
  template: `
    <nz-date-picker
      [nzAllowClear]="allowClear()"
      [nzFormat]="format()"
      [nzId]="inputId() ?? null"
      [nzInputReadOnly]="inputReadOnly()"
      [nzPlaceHolder]="placeholder()"
      [formControl]="control"
      (focusout)="touched()"
    />
  `,
})
export class DatePicker extends FieldValue<Date> {
  readonly allowClear = input(true, { transform: booleanAttribute });
  readonly inputReadOnly = input(false, { transform: booleanAttribute });
  readonly format = input('yyyy-MM-dd');
  readonly inputId = input<string>();
  readonly placeholder = input('');
}

@Component({
  selector: 'app-time-picker',
  imports: [ReactiveFormsModule, NzTimePickerModule],
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => TimePicker), multi: true },
    { provide: NzDateAdapter, useClass: NativeDateAdapter },
  ],
  styles: ':host { display: inline-block; } nz-time-picker { width: 100%; }',
  template: `
    <nz-time-picker
      [nzAllowEmpty]="allowEmpty()"
      [nzFormat]="format()"
      [nzId]="inputId() ?? null"
      [nzMinuteStep]="minuteStep()"
      [nzPopupClassName]="popupClassName()"
      [formControl]="control"
      (focusout)="touched()"
    />
  `,
})
export class TimePicker extends FieldValue<Date> {
  readonly allowEmpty = input(true, { transform: booleanAttribute });
  readonly format = input('HH:mm:ss');
  readonly inputId = input<string>();
  readonly minuteStep = input(1);
  readonly popupClassName = input('');
}
