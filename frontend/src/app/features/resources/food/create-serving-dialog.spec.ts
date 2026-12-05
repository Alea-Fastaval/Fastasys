import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { NZ_MODAL_DATA, NzModalRef } from 'ng-zorro-antd/modal';
import { TranslationService } from '@shared/services';
import { assert, expect, it, onTestFinished, vi } from 'vitest';
import { CreateServingDialog } from './create-serving-dialog';
import { FoodApi } from './food-api';

it('opens the calendar and clock pickers and saves the selected local day and times', async () => {
  const createServing = vi.fn().mockResolvedValue({ id: 7 });
  // jsdom has no layout or scrollTo implementation.
  Object.defineProperty(HTMLElement.prototype, 'scrollTo', { configurable: true, value: vi.fn() });
  onTestFinished(() => {
    Reflect.deleteProperty(HTMLElement.prototype, 'scrollTo');
  });
  await TestBed.configureTestingModule({
    imports: [CreateServingDialog],
    providers: [
      { provide: FoodApi, useValue: { createServing } },
      { provide: NZ_MODAL_DATA, useValue: null },
      { provide: NzModalRef, useValue: { close: vi.fn() } },
      {
        provide: TranslationService,
        useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
      },
    ],
  }).compileComponents();
  const fixture = TestBed.createComponent(CreateServingDialog);
  const form = fixture.componentInstance;
  form.date = new Date(2027, 2, 23);
  form.mealPeriod = 'Dinner';
  fixture.detectChanges();
  await fixture.whenStable();
  const root = fixture.nativeElement as HTMLElement;
  const date = root.querySelector<HTMLInputElement>('input#serving-date');
  assert(date);
  date.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
  date.click();
  await fixture.whenStable();
  const day = [...document.querySelectorAll<HTMLButtonElement>('.ant-picker-cell-in-view')].find(
    cell => cell.textContent?.trim() === '24',
  );
  assert(day);
  day.click();
  await fixture.whenStable();
  for (const [name, hour, minute] of [
    ['startsAt', '17', '00'],
    ['endsAt', '19', '30'],
  ]) {
    const input = root.querySelector<HTMLInputElement>('#serving-' + name);
    assert(input);
    input.click();
    await fixture.whenStable();
    const columns = document.querySelectorAll('.ant-picker-time-panel-column');
    for (const [index, value] of [hour, minute].entries()) {
      const cell = Array.from(columns[index]?.querySelectorAll<HTMLElement>('.ant-picker-time-panel-cell') ?? []).find(
        option => option.textContent?.trim() === value,
      );
      assert(cell);
      cell.click();
      await fixture.whenStable();
    }
    root.querySelector('form')?.click();
    await fixture.whenStable();
    expect(input.value).toBe(hour + ':' + minute);
  }
  await form.save();
  expect(createServing).toHaveBeenCalledWith({
    date: '2027-03-24',
    mealPeriod: 'Dinner',
    startsAt: '17:00',
    endsAt: '19:30',
  });
});

it('opens an existing serving with its times and saves the edit against the same serving', async () => {
  const serving = { id: 8, date: '2027-03-25', mealPeriod: 'Lunch', startsAt: '12:30:00', endsAt: '14:30:00' };
  const updateServing = vi.fn().mockResolvedValue({ ...serving, endsAt: '15:00:00' });
  const close = vi.fn();
  await TestBed.configureTestingModule({
    imports: [CreateServingDialog],
    providers: [
      { provide: NZ_MODAL_DATA, useValue: serving },
      { provide: FoodApi, useValue: { updateServing } },
      { provide: NzModalRef, useValue: { close } },
      {
        provide: TranslationService,
        useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
      },
    ],
  }).compileComponents();
  const fixture = TestBed.createComponent(CreateServingDialog);
  fixture.detectChanges();
  await fixture.whenStable();
  const root = fixture.nativeElement as HTMLElement;
  expect(root.querySelector('[name="date"]')).toBeNull();
  expect(root.textContent).toMatch(/Thursday.*Lunch/);
  await vi.waitFor(() => expect(root.querySelector<HTMLInputElement>('#serving-endsAt')?.value).toBe('14:30'));
  fixture.componentInstance.endsAt = new Date(2027, 2, 25, 15, 0);
  await fixture.componentInstance.save();
  expect(updateServing).toHaveBeenCalledExactlyOnceWith(8, '12:30', '15:00');
  expect(close).toHaveBeenCalledWith({ ...serving, endsAt: '15:00:00' });
});
