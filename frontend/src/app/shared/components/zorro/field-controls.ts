import { ChangeDetectorRef, Directive, Input, OnChanges, SimpleChanges, booleanAttribute, inject } from '@angular/core';
import { NzDatePickerComponent } from 'ng-zorro-antd/date-picker';
import { NzRadioGroupComponent, NzRadioComponent } from 'ng-zorro-antd/radio';
import { NzTimePickerComponent } from 'ng-zorro-antd/time-picker';
import { forwardInputChanges } from './apply-inputs';

@Directive({ selector: 'nz-radio-group[appRadioGroup]' })
export class RadioGroupControls implements OnChanges {
  private readonly control = inject(NzRadioGroupComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() public set name(value: NzRadioGroupComponent['nzName']) {
    this.control.nzName = value;
  }

  ngOnChanges(changes: SimpleChanges): void {
    forwardInputChanges(
      changes,
      {
        name: 'nzName',
      },
      mapped => this.control.ngOnChanges(mapped),
    );
    this.cdr.markForCheck();
  }
}

@Directive({ selector: 'label[appRadioChoice]' })
export class RadioChoiceControls {
  private readonly control = inject(NzRadioComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() public set value(value: NzRadioComponent['nzValue']) {
    this.control.nzValue = value;
    this.cdr.markForCheck();
  }
}

@Directive({ selector: 'nz-date-picker[appDatePicker]' })
export class DatePickerControls implements OnChanges {
  private readonly control = inject(NzDatePickerComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input({ transform: booleanAttribute }) public set allowClear(value: NzDatePickerComponent['nzAllowClear']) {
    this.control.nzAllowClear = value;
  }
  @Input({ transform: booleanAttribute }) public set disabled(value: NzDatePickerComponent['nzDisabled']) {
    this.control.nzDisabled = value;
  }
  @Input() public set format(value: NzDatePickerComponent['nzFormat']) {
    this.control.nzFormat = value;
  }
  @Input() public set inputId(value: NzDatePickerComponent['nzId']) {
    this.control.nzId = value;
  }
  @Input({ transform: booleanAttribute }) public set inputReadOnly(value: NzDatePickerComponent['nzInputReadOnly']) {
    this.control.nzInputReadOnly = value;
  }
  @Input() public set placeholder(value: NzDatePickerComponent['nzPlaceHolder']) {
    this.control.nzPlaceHolder = value;
  }

  ngOnChanges(changes: SimpleChanges): void {
    forwardInputChanges(
      changes,
      {
        allowClear: 'nzAllowClear',
        disabled: 'nzDisabled',
        format: 'nzFormat',
        inputId: 'nzId',
        inputReadOnly: 'nzInputReadOnly',
        placeholder: 'nzPlaceHolder',
      },
      mapped => this.control.ngOnChanges(mapped),
    );
    this.cdr.markForCheck();
  }
}

@Directive({ selector: 'nz-time-picker[appTimePicker]' })
export class TimePickerControls implements OnChanges {
  private readonly control = inject(NzTimePickerComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input({ transform: booleanAttribute }) public set allowEmpty(value: NzTimePickerComponent['nzAllowEmpty']) {
    this.control.nzAllowEmpty = value;
  }
  @Input({ transform: booleanAttribute }) public set disabled(value: NzTimePickerComponent['nzDisabled']) {
    this.control.nzDisabled = value;
  }
  @Input() public set format(value: NzTimePickerComponent['nzFormat']) {
    this.control.nzFormat = value;
  }
  @Input() public set inputId(value: NzTimePickerComponent['nzId']) {
    this.control.nzId = value;
  }
  @Input() public set minuteStep(value: NzTimePickerComponent['nzMinuteStep']) {
    this.control.nzMinuteStep = value;
  }
  @Input() public set popupClassName(value: NzTimePickerComponent['nzPopupClassName']) {
    this.control.nzPopupClassName = value;
  }

  ngOnChanges(changes: SimpleChanges): void {
    forwardInputChanges(
      changes,
      {
        allowEmpty: 'nzAllowEmpty',
        disabled: 'nzDisabled',
        format: 'nzFormat',
        inputId: 'nzId',
        minuteStep: 'nzMinuteStep',
        popupClassName: 'nzPopupClassName',
      },
      mapped => this.control.ngOnChanges(mapped),
    );
    this.cdr.markForCheck();
  }
}
