import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { TranslationService } from '@shared/services';
import { expect, it, vi } from 'vitest';
import { FoodApi, FoodServing } from './food-api';
import { FoodTypeDialog } from './food-type-dialog';

const lunch: FoodServing = {
  id: 5,
  date: '2027-03-25',
  mealPeriod: 'Lunch',
  startsAt: '12:30:00',
  endsAt: '14:30:00',
  isCurrent: false,
  foodTypeIds: [9],
};
const dish = { id: 9, name: 'Falafel', nameEnglish: 'Falafel', diet: 'Vegan', price: 45, mealPeriod: 'Lunch' };

it.each([
  { type: null, servings: [lunch], initialServing: null },
  { type: dish, servings: [lunch], initialServing: lunch.id },
  { type: dish, servings: [lunch, { ...lunch, id: 6, date: '2027-03-26' }], initialServing: null },
])(
  'saves one serving and only preselects a single existing assignment ($initialServing)',
  async ({ type, servings, initialServing }) => {
    const saveType = vi.fn().mockResolvedValue(dish);
    const close = vi.fn();
    await TestBed.configureTestingModule({
      imports: [FoodTypeDialog],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: { type, servings } },
        { provide: MatDialogRef, useValue: { close } },
        { provide: FoodApi, useValue: { saveType } },
        {
          provide: TranslationService,
          useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(FoodTypeDialog);
    const dialog = fixture.componentInstance;
    expect(dialog.fields.servingId).toBe(initialServing);
    expect(dialog.fields.name).toBe(type?.name ?? '');
    dialog.fields.nameEnglish = 'Falafel wrap';
    dialog.changeServing(lunch.id);
    await dialog.save();
    expect(saveType).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({ nameEnglish: 'Falafel wrap', mealPeriod: 'Lunch', servingId: lunch.id }),
      type?.id ?? null,
    );
    expect(close).toHaveBeenCalledWith(dish);
  },
);
