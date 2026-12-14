import {
  AfterViewInit,
  ChangeDetectorRef,
  Component,
  ElementRef,
  OnChanges,
  SimpleChanges,
  ViewChild,
  booleanAttribute,
  forwardRef,
  inject,
  input,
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
    '[attr.data-input-type]': 'type()',
    '[attr.data-multiline]': 'multiline() ? "" : null',
  },
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => Input), multi: true },
    { provide: NG_VALIDATORS, useExisting: forwardRef(() => Input), multi: true },
  ],
})
export class Input implements AfterViewInit, OnChanges, ControlValueAccessor, Validator {
  readonly type = input('text');
  readonly label = input<string | null>(null);
  readonly inputId = input<string | null>(null);
  readonly name = input<string | null>(null);
  readonly placeholder = input('');
  readonly autocomplete = input<string | null>(null);
  readonly autocapitalize = input<string | null>(null);
  readonly inputmode = input<string | null>(null);
  readonly enterkeyhint = input<string | null>(null);
  readonly spellcheck = input<boolean | string | null>(null);
  readonly rows = input<string | number | null>(null);
  readonly maxlength = input<number | string | null>(null);
  readonly min = input<number | string | null>(null);
  readonly max = input<number | string | null>(null);
  readonly step = input<number | string | null>(null);
  readonly pattern = input<string | null>(null);
  readonly ariaLabel = input<string | null>(null);
  readonly ariaDescribedBy = input<string | null>(null);
  readonly ariaInvalid = input<string | null>(null);
  readonly disabled = input(false, { transform: booleanAttribute });
  readonly required = input(false, { transform: booleanAttribute });
  readonly readOnly = input(false, { transform: booleanAttribute });
  readonly multiline = input(false, { transform: booleanAttribute });
  readonly autofocus = input(false, { transform: booleanAttribute });
  readonly focusAtEnd = input(false, { transform: booleanAttribute });

  @ViewChild('field', { read: ElementRef }) private readonly field?: ElementRef<NativeField>;
  private readonly cdr = inject(ChangeDetectorRef);
  protected readonly generatedId = `fastasys-input-${nextInputId++}`;

  protected get fieldId(): string | null {
    return this.inputId() || (this.label() ? this.generatedId : null);
  }
  protected displayValue = '';
  protected formDisabled = false;
  protected composing = false;
  private onChange: (value: InputValue) => void = () => undefined;
  private onTouched: () => void = () => undefined;
  private onValidatorChange: () => void = () => undefined;

  public ngAfterViewInit(): void {
    const focusAtEnd = this.focusAtEnd();
    if (!focusAtEnd && !this.autofocus()) return;
    this.focus();
    if (focusAtEnd) this.setSelectionRange(this.currentValue.length, this.currentValue.length);
  }

  readonly value = input<InputValue>(null);

  public ngOnChanges(changes: SimpleChanges<Input>): void {
    if (changes.value) this.writeValue(this.value());
    if (changes.min || changes.max || changes.type || changes.multiline) this.onValidatorChange();
  }

  // The field's live value can differ from its last bound value while editing.
  public get currentValue(): string {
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
    if (this.type() !== 'number' || this.multiline()) return null;
    const minimum = this.min();
    const maximum = this.max();
    const min = minimum === null ? null : Validators.min(Number(minimum))(control);
    const max = maximum === null ? null : Validators.max(Number(maximum))(control);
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
