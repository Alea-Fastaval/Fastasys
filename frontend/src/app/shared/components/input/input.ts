import {
  AfterViewInit,
  ChangeDetectorRef,
  Component,
  ElementRef,
  Input as Bind,
  ViewChild,
  booleanAttribute,
  forwardRef,
  inject,
} from '@angular/core';
import {
  AbstractControl,
  ControlValueAccessor,
  NG_VALIDATORS,
  NG_VALUE_ACCESSOR,
  ValidationErrors,
  Validator,
  Validators,
} from '@angular/forms';
import { NzInputDirective } from 'ng-zorro-antd/input';

type NativeField = HTMLInputElement | HTMLTextAreaElement;
type InputValue = string | number | null;

let nextInputId = 0;

@Component({
  selector: 'app-input',
  imports: [NzInputDirective],
  templateUrl: './input.html',
  styleUrl: './input.scss',
  host: {
    '[attr.data-input-type]': 'type',
    '[attr.data-multiline]': 'multiline ? "" : null',
  },
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => Input), multi: true },
    { provide: NG_VALIDATORS, useExisting: forwardRef(() => Input), multi: true },
  ],
})
export class Input implements AfterViewInit, ControlValueAccessor, Validator {
  @Bind() type = 'text';
  @Bind() label: string | null = null;
  @Bind() inputId: string | null = null;
  @Bind() name: string | null = null;
  @Bind() placeholder = '';
  @Bind() autocomplete: string | null = null;
  @Bind() autocapitalize: string | null = null;
  @Bind() inputmode: string | null = null;
  @Bind() enterkeyhint: string | null = null;
  @Bind() spellcheck: boolean | string | null = null;
  @Bind() rows: string | number | null = null;
  @Bind() maxlength: number | string | null = null;
  @Bind() public set min(value: number | string | null) {
    this.minimum = value;
    this.onValidatorChange();
  }
  public get min(): number | string | null {
    return this.minimum;
  }
  @Bind() public set max(value: number | string | null) {
    this.maximum = value;
    this.onValidatorChange();
  }
  public get max(): number | string | null {
    return this.maximum;
  }
  @Bind() step: number | string | null = null;
  @Bind() pattern: string | null = null;
  @Bind() ariaLabel: string | null = null;
  @Bind() ariaDescribedBy: string | null = null;
  @Bind() ariaInvalid: string | null = null;
  @Bind({ transform: booleanAttribute }) disabled = false;
  @Bind({ transform: booleanAttribute }) required = false;
  @Bind({ transform: booleanAttribute }) readOnly = false;
  @Bind({ transform: booleanAttribute }) multiline = false;
  @Bind({ transform: booleanAttribute }) autofocus = false;
  @Bind({ transform: booleanAttribute }) focusAtEnd = false;

  @ViewChild('field', { read: ElementRef }) private readonly field?: ElementRef<NativeField>;
  private readonly cdr = inject(ChangeDetectorRef);
  protected readonly generatedId = `fastasys-input-${nextInputId++}`;

  protected get fieldId(): string | null {
    return this.inputId || (this.label ? this.generatedId : null);
  }
  protected displayValue = '';
  protected formDisabled = false;
  protected composing = false;
  private minimum: number | string | null = null;
  private maximum: number | string | null = null;
  private onChange: (value: InputValue) => void = () => undefined;
  private onTouched: () => void = () => undefined;
  private onValidatorChange: () => void = () => undefined;

  public ngAfterViewInit(): void {
    if (!this.focusAtEnd && !this.autofocus) return;
    this.focus();
    if (this.focusAtEnd) this.setSelectionRange(this.value.length, this.value.length);
  }

  @Bind() public set value(value: InputValue) {
    this.writeValue(value);
  }
  public get value(): string {
    return this.field?.nativeElement.value ?? this.displayValue;
  }

  public get selectionStart(): number | null {
    return this.field?.nativeElement.selectionStart ?? null;
  }
  public get selectionEnd(): number | null {
    return this.field?.nativeElement.selectionEnd ?? null;
  }
  public focus(): void {
    this.field?.nativeElement.focus();
  }
  public select(): void {
    this.field?.nativeElement.select();
  }
  public setSelectionRange(start: number, end: number): void {
    this.field?.nativeElement.setSelectionRange(start, end);
  }

  public writeValue(value: InputValue): void {
    this.displayValue = value === null || value === undefined ? '' : String(value);
    const field = this.field?.nativeElement;
    if (field && field.value !== this.displayValue) field.value = this.displayValue;
    this.cdr.markForCheck();
  }
  public registerOnChange(fn: (value: InputValue) => void): void {
    this.onChange = fn;
  }
  public registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }
  public setDisabledState(disabled: boolean): void {
    this.formDisabled = disabled;
    this.cdr.markForCheck();
  }
  public registerOnValidatorChange(fn: () => void): void {
    this.onValidatorChange = fn;
  }
  public validate(control: AbstractControl): ValidationErrors | null {
    if (this.type !== 'number' || this.multiline) return null;
    const min = this.min === null ? null : Validators.min(Number(this.min))(control);
    const max = this.max === null ? null : Validators.max(Number(this.max))(control);
    return min ?? max;
  }

  protected touch(): void {
    this.onTouched();
  }
  protected capture(event: Event): void {
    const field = event.target as NativeField;
    this.displayValue = field.value;
    if (this.composing) return;
    this.onChange(
      field instanceof HTMLInputElement && field.type === 'number'
        ? Number.isNaN(field.valueAsNumber)
          ? null
          : field.valueAsNumber
        : field.value,
    );
  }
  protected endComposition(event: CompositionEvent): void {
    this.composing = false;
    this.capture(event);
  }
}
