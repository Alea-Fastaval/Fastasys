import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormsModule } from '@angular/forms';
import { assert, expect, it } from 'vitest';
import { Input } from './input';

@Component({
  imports: [FormsModule, Input],
  template: `
    <form #form="ngForm" novalidate>
      <label for="quantity">Portions</label>
      <app-input
        inputId="quantity"
        name="quantity"
        type="number"
        min="2"
        [max]="maximum()"
        required
        [(ngModel)]="quantity"
        #quantityModel="ngModel"
      />
      <app-input multiline inputId="notes" name="notes" rows="3" maxlength="20" [(ngModel)]="notes" #field />
      <app-input inputId="date" name="date" type="datetime-local" value="2027-03-24T10:00" />
      <button id="focus" type="button" (click)="field.focus()">Focus notes</button>
      <button id="reset" type="button" (click)="form.resetForm({ quantity: 3, notes: 'Reset' })">Reset</button>
      <span id="validation">{{ quantityModel.valid }} / {{ quantityModel.touched }}</span>
    </form>
  `,
})
class FormHost {
  quantity: number | null = 2;
  readonly maximum = signal(5);
  notes = 'Initial';
}

it('keeps the native field IDs, browser validation, numeric model, form reset and focus API', async () => {
  const fixture = TestBed.createComponent(FormHost);
  const el = fixture.nativeElement as HTMLElement;
  const refresh = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  await refresh();
  const number = el.querySelector<HTMLInputElement>('input#quantity');
  const notes = el.querySelector<HTMLTextAreaElement>('textarea#notes');
  const date = el.querySelector<HTMLInputElement>('input#date');
  assert(number);
  assert(notes);
  assert(date);
  const valid = () => el.querySelector('#validation')?.textContent?.trim();
  expect(el.querySelector<HTMLLabelElement>('label')?.control).toBe(number);
  expect(number.value).toBe('2');
  expect(number.required).toBe(true);
  expect(date.value).toBe('2027-03-24T10:00');
  expect(notes.rows).toBe(3);
  expect(notes.maxLength).toBe(20);
  expect(valid()).toBe('true / false');
  number.value = '1';
  number.dispatchEvent(new Event('input', { bubbles: true }));
  number.dispatchEvent(new Event('blur'));
  await refresh();
  expect(fixture.componentInstance.quantity).toBe(1);
  expect(number.validity.rangeUnderflow).toBe(true);
  expect(valid()).toBe('false / true');
  number.value = '';
  number.dispatchEvent(new Event('input', { bubbles: true }));
  await refresh();
  expect(fixture.componentInstance.quantity).toBeNull();
  expect(number.validity.valueMissing).toBe(true);
  const reset = el.querySelector<HTMLButtonElement>('#reset');
  assert(reset);
  reset.click();
  await refresh();
  expect(number.value).toBe('3');
  expect(notes.value).toBe('Reset');
  expect(valid()).toBe('true / false');
  fixture.componentInstance.maximum.set(2);
  await refresh();
  expect(valid()).toBe('false / false');
  const focus = el.querySelector<HTMLButtonElement>('#focus');
  assert(focus);
  focus.click();
  expect(document.activeElement).toBe(notes);
});

@Component({
  imports: [Input],
  template: `
    <app-input [label]="label()" />
    <app-input multiline label="Notes" />
    <app-input label="Explicit" inputId="known-field" />
    <app-input ariaLabel="Search" />
  `,
})
class LabelsHost {
  readonly label = signal('Name');
}

it('links visible labels to distinct native fields and supports translated labels and explicit IDs', () => {
  const fixture = TestBed.createComponent(LabelsHost);
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  const [name, notes, explicit] = Array.from(el.querySelectorAll('label'));
  const [nameInput, notesInput, explicitInput, search] = Array.from(el.querySelectorAll('input, textarea'));
  expect(name.textContent?.trim()).toBe('Name');
  expect(name.control).toBe(nameInput);
  expect(notes.control).toBe(notesInput);
  expect(name.htmlFor).not.toBe(notes.htmlFor);
  expect(explicit.htmlFor).toBe('known-field');
  expect(explicit.control).toBe(explicitInput);
  expect(search.getAttribute('aria-label')).toBe('Search');
  const id = name.htmlFor;
  fixture.componentInstance.label.set('Navn');
  fixture.detectChanges();
  expect(name.textContent?.trim()).toBe('Navn');
  expect(name.htmlFor).toBe(id);
  expect(name.control).toBe(nameInput);
});
