import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { assert, expect, it } from 'vitest';
import { Checkbox, CheckboxControl } from './checkbox';

@Component({
  imports: [Checkbox, CheckboxControl, ReactiveFormsModule],
  template: `
    <app-checkbox [formControl]="control">Private expense</app-checkbox>
    <app-checkbox [checked]="selected" (checkedChange)="selected = $event">Show archived</app-checkbox>
    <label><input appCheckbox type="checkbox" required />Accept</label>
  `,
})
class CheckboxHost {
  readonly control = new FormControl(false, { nonNullable: true });
  selected = false;
}

it('keeps form value, touched, disabled and reset synchronized with the native checkbox', () => {
  const fixture = TestBed.createComponent(CheckboxHost);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const checkbox = element.querySelector<HTMLInputElement>('app-checkbox input');
  assert(checkbox);
  expect(checkbox.labels?.[0].textContent?.trim()).toBe('Private expense');
  checkbox.click();
  checkbox.dispatchEvent(new Event('blur'));
  expect(fixture.componentInstance.control.value).toBe(true);
  expect(fixture.componentInstance.control.touched).toBe(true);
  fixture.componentInstance.control.reset();
  expect(checkbox.checked).toBe(false); // Reset writes through even before another render.
  fixture.detectChanges();
  expect(checkbox.checked).toBe(false);
  fixture.componentInstance.control.disable();
  fixture.detectChanges();
  expect(checkbox.disabled).toBe(true);
  checkbox.click();
  expect(fixture.componentInstance.control.value).toBe(false);
});

it('supports explicit checked changes and preserves required native validation', () => {
  const fixture = TestBed.createComponent(CheckboxHost);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const [, controlled, required] = element.querySelectorAll<HTMLInputElement>('input[type=checkbox]');
  controlled.click();
  expect(fixture.componentInstance.selected).toBe(true);
  expect(required.checkValidity()).toBe(false);
  required.click();
  expect(required.checkValidity()).toBe(true);
});
