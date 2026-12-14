import {
  ChangeDetectorRef,
  Component,
  Directive,
  ElementRef,
  EventEmitter,
  Input,
  Output,
  Renderer2,
  booleanAttribute,
  forwardRef,
  inject,
  ViewChild,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';

/** Use on a native checkbox when an existing field must keep browser validation or native events. */
@Directive({
  selector: 'input[type=checkbox][appCheckbox]',
  host: { class: 'fs-checkbox-control' },
})
// eslint-disable-next-line @typescript-eslint/no-extraneous-class -- Applied through Angular host metadata.
export class CheckboxControl {}

@Component({
  selector: 'app-checkbox',
  imports: [CheckboxControl],
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => Checkbox), multi: true }],
  styles: `
    :host {
      display: inline-flex;
      max-inline-size: 100%;
    }
    label {
      display: inline-flex;
      align-items: flex-start;
      gap: var(--fs-space-1);
      cursor: pointer;
    }
    label:has(input:disabled) {
      cursor: not-allowed;
      color: var(--fs-muted);
    }
  `,
  template: `
    <label>
      <input
        #nativeCheckbox
        appCheckbox
        type="checkbox"
        [attr.name]="name"
        [checked]="formValue ?? checked"
        [disabled]="disabled || formDisabled"
        (change)="change($any($event.target).checked)"
        (blur)="touch()"
      />
      <span><ng-content /></span>
    </label>
  `,
})
export class Checkbox implements ControlValueAccessor {
  @Input({ transform: booleanAttribute }) checked = false;
  @Input({ transform: booleanAttribute }) disabled = false;
  @Input() name: string | null = null;
  @Output() readonly checkedChange = new EventEmitter<boolean>();

  @ViewChild('nativeCheckbox', { static: true, read: ElementRef })
  private readonly nativeCheckbox?: ElementRef<HTMLInputElement>;
  private readonly cdr = inject(ChangeDetectorRef);
  private readonly renderer = inject(Renderer2);
  protected formValue: boolean | undefined;
  protected formDisabled = false;
  private onChange: (value: boolean) => void = () => undefined;
  protected touch: () => void = () => undefined;

  public writeValue(value: boolean | null): void {
    this.formValue = value === true;
    const native = this.nativeCheckbox;
    // A native click may change checked before Angular has rendered the new value.
    // In that case a same-turn form reset still needs to update the DOM.
    if (native) this.renderer.setProperty(native.nativeElement, 'checked', this.formValue);
    this.cdr.markForCheck();
  }
  public registerOnChange(fn: (value: boolean) => void): void {
    this.onChange = fn;
  }
  public registerOnTouched(fn: () => void): void {
    this.touch = fn;
  }
  public setDisabledState(disabled: boolean): void {
    this.formDisabled = disabled;
    this.cdr.markForCheck();
  }
  protected change(value: boolean): void {
    if (this.formValue !== undefined) this.formValue = value;
    this.onChange(value);
    this.checkedChange.emit(value);
  }
}
