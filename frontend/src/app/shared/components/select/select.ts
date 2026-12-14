import {
  type AfterViewChecked,
  booleanAttribute,
  Component,
  computed,
  ContentChildren,
  ElementRef,
  forwardRef,
  inject,
  signal,
  type QueryList,
  input,
  output,
} from '@angular/core';
import { type ControlValueAccessor, FormsModule, NG_VALUE_ACCESSOR } from '@angular/forms';
import { NzSelectModule } from 'ng-zorro-antd/select';

// NG-ZORRO treats null as no selection, so keep the visible blank choice keyboard-selectable via a private token.
const emptyValue = Symbol('empty select option');

export interface SelectOption<T> {
  value: T;
  label: string;
  disabled?: boolean;
  groupLabel?: string;
}

@Component({
  selector: 'app-select-group',
  template: '<ng-content />',
})
export class SelectGroup {
  readonly label = input.required<string>();
}

@Component({
  selector: 'app-select-option',
  template: '',
})
export class SelectChoice<T> {
  readonly value = input.required<T | null>();
  readonly label = input.required<string, string | number | null>({
    transform: value => String(value ?? ''),
  });
  readonly disabled = input(false, { transform: booleanAttribute });
  readonly group = inject(SelectGroup, { optional: true });
}

@Component({
  selector: 'app-select',
  imports: [FormsModule, NzSelectModule],
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => Select), multi: true }],
  host: { '(click)': 'preventLabelRetoggle($event)' },
  template: `
    @if (native()) {
      <select
        [attr.id]="inputId()"
        [attr.aria-label]="ariaLabel()"
        [attr.aria-invalid]="ariaInvalid()"
        [attr.aria-describedby]="ariaDescribedBy()"
        [required]="required()"
        [disabled]="isDisabled"
        (change)="chooseNative($event)"
        (blur)="markTouched()"
      >
        @for (group of nativeGroups(); track $index) {
          @if (group.label !== undefined) {
            <optgroup [label]="group.label">
              @for (option of group.options; track option.key) {
                <option
                  [value]="option.key"
                  [selected]="compareWith()(displayValue(), option.value)"
                  [disabled]="!!option.disabled"
                >
                  {{ option.label }}
                </option>
              }
            </optgroup>
          } @else {
            @for (option of group.options; track option.key) {
              <option
                [value]="option.key"
                [selected]="compareWith()(displayValue(), option.value)"
                [disabled]="!!option.disabled"
              >
                {{ option.label }}
              </option>
            }
          }
        }
      </select>
    } @else {
      <nz-select
        [nzId]="inputId()"
        [nzDisabled]="isDisabled"
        [nzPlaceHolder]="placeholder() ?? blankOption()?.label ?? null"
        [nzOptions]="zorroOptions()"
        [nzShowSearch]="searchable()"
        [nzAllowClear]="clearable()"
        [nzAutoFocus]="autofocus()"
        [nzStatus]="ariaInvalid() === 'true' ? 'error' : ''"
        [compareWith]="compareZorroValues"
        [ngModel]="zorroValue()"
        [ngModelOptions]="{ standalone: true }"
        (ngModelChange)="chooseZorro($event)"
        (nzBlur)="markTouched()"
      />
    }
  `,
  styles: `
    :host,
    nz-select {
      display: inline-block;
      max-width: 100%;
      min-width: 0;
    }
    nz-select,
    select {
      width: 100%;
    }
    select {
      box-sizing: border-box;
      min-width: 0;
      min-height: var(--app-select-native-height, var(--fs-control-height, 32px));
      padding-inline: 10px;
      color: var(--fs-text);
      background: var(--fs-surface);
      border: 1px solid var(--fs-control-border);
      border-radius: var(--fs-radius, 6px);
      font: inherit;
    }
    select[aria-invalid='true'] {
      border-color: var(--fs-danger, #b42318);
    }
  `,
})
export class Select<T> implements ControlValueAccessor, AfterViewChecked {
  readonly inputId = input<string | null>(null);
  readonly disabled = input(false, { transform: booleanAttribute });
  readonly required = input(false, { transform: booleanAttribute });
  // Real modal dialogs need an in-dialog control; signup uses the browser’s native form validation.
  readonly native = input(false, { transform: booleanAttribute });
  readonly autofocus = input(false, { transform: booleanAttribute });
  readonly placeholder = input<string | null>(null);
  readonly searchable = input(false, { transform: booleanAttribute });
  readonly clearable = input(false, { transform: booleanAttribute });
  readonly ariaLabel = input<string | null>(null);
  readonly ariaInvalid = input<string | null>(null);
  readonly ariaDescribedBy = input<string | null>(null);
  readonly compareWith = input<(a: any, b: any) => boolean>(Object.is);
  // Template-driven forms use the CVA; existing lightweight filters can still use value/valueChange.
  readonly valueChange = output<any>();

  readonly options = input<readonly SelectOption<T>[]>([]);
  readonly value = input<T | null>(null);

  private readonly choices = signal<readonly SelectChoice<T>[]>([]);
  @ContentChildren(SelectChoice, { descendants: true })
  public set projectedChoices(items: QueryList<SelectChoice<T>>) {
    this.choices.set(items.toArray());
  }

  private readonly formValue = signal<T | null | undefined>(undefined);
  private readonly formDisabled = signal(false);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  readonly displayValue = computed(() => (this.formValue() === undefined ? this.value() : this.formValue()));
  public get isDisabled(): boolean {
    return this.disabled() || this.formDisabled();
  }
  private readonly allOptions = computed(() => [
    ...this.options(),
    ...this.choices().map(choice => ({
      value: choice.value(),
      label: choice.label(),
      disabled: choice.disabled(),
      groupLabel: choice.group?.label(),
    })),
  ]);
  readonly blankOption = computed(() => this.allOptions().find(option => option.value === null));
  readonly zorroOptions = computed(() =>
    this.allOptions().map(option => ({
      ...option,
      value: option.value === null ? emptyValue : option.value,
    })),
  );
  readonly zorroValue = computed(() =>
    this.displayValue() === null && this.blankOption() ? emptyValue : this.displayValue(),
  );
  readonly compareZorroValues = (a: unknown, b: unknown): boolean =>
    a === emptyValue || b === emptyValue ? a === b : this.compareWith()(a, b);
  private readonly nativeOptions = computed(() => {
    const options = this.allOptions();
    const keys = new Set(options.flatMap(option => (typeof option.value === 'string' ? [String(option.value)] : [])));
    return options.map((option, index) => {
      if (typeof option.value === 'string' || option.value === null) {
        return { ...option, key: String(option.value ?? '') };
      }
      let key = String(index);
      while (keys.has(key)) key = ':' + key;
      keys.add(key);
      return { ...option, key };
    });
  });
  readonly nativeGroups = computed(() => {
    const groups: { label?: string; options: (SelectOption<T | null> & { key: string })[] }[] = [];
    for (const option of this.nativeOptions()) {
      const previous = groups.at(-1);
      if (previous && previous.label === option.groupLabel) {
        previous.options.push(option);
      } else {
        groups.push({ label: option.groupLabel, options: [option] });
      }
    }
    return groups;
  });

  private onChange: (value: T | null) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  public ngAfterViewChecked(): void {
    // NG-ZORRO exposes the native input's id, but does not forward these attributes to it.
    if (this.native()) return;
    const inputElement = this.host.nativeElement.querySelector('nz-select input');
    if (!inputElement) return;
    const attributes = {
      'aria-label': this.ariaLabel(),
      'aria-invalid': this.ariaInvalid(),
      'aria-describedby': this.ariaDescribedBy(),
      'aria-required': this.required() ? 'true' : null,
    };
    for (const [attribute, value] of Object.entries(attributes)) {
      if (value === null) inputElement.removeAttribute(attribute);
      else if (inputElement.getAttribute(attribute) !== value) inputElement.setAttribute(attribute, value);
    }
  }

  public writeValue(value: T | null): void {
    this.formValue.set(value);
  }

  public registerOnChange(fn: (value: T | null) => void): void {
    this.onChange = fn;
  }

  public registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  public setDisabledState(disabled: boolean): void {
    this.formDisabled.set(disabled);
  }

  public choose(value: T | null): void {
    if (this.formValue() !== undefined) this.formValue.set(value);
    this.onChange(value);
    this.valueChange.emit(value);
  }

  public chooseZorro(value: T | null | typeof emptyValue): void {
    this.choose(value === emptyValue ? null : value);
  }

  public chooseNative(event: Event): void {
    const option = this.nativeOptions().find(option => option.key === (event.target as HTMLSelectElement).value);
    if (option && !option.disabled) this.choose(option.value);
  }

  public preventLabelRetoggle(event: MouseEvent): void {
    const target = event.target;
    if (!this.native() && target instanceof Element && target.closest('label') && !target.matches('input')) {
      // The Zorro surface already toggles the popup; don't let the enclosing label click the input again.
      event.preventDefault();
    }
  }

  public markTouched(): void {
    this.onTouched();
  }
}
