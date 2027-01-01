import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { NZ_MODAL_DATA, NzModalRef } from 'ng-zorro-antd/modal';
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
const dish = {
  id: 9,
  name: 'Falafel',
  nameEnglish: 'Falafel',
  diet: 'Vegan',
  price: 45,
  mealPeriod: 'Lunch',
  descriptionDanish: 'Dagens ret',
  descriptionEnglish: 'Daily dish',
  isOfferedInSignup: false,
};
const nextLunch = { ...lunch, id: 6, date: '2027-03-26' };

it.each([
  { type: null, servings: [lunch], initialServing: null },
  { type: dish, servings: [lunch], initialServing: lunch.id },
  { type: dish, servings: [lunch, nextLunch], initialServing: null },
  { type: null, servings: [lunch, nextLunch], initialServing: nextLunch.id, initialServingId: nextLunch.id },
])(
  'saves one serving and preselects the requested or single assigned serving ($initialServing)',
  async ({ type, servings, initialServing, initialServingId }) => {
    const saveType = vi.fn().mockResolvedValue(dish);
    const close = vi.fn();
    await TestBed.configureTestingModule({
      imports: [FoodTypeDialog],
      providers: [
        { provide: NZ_MODAL_DATA, useValue: { type, servings, initialServingId } },
        { provide: NzModalRef, useValue: { close } },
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
    expect(dialog.fields.isOfferedInSignup).toBe(type?.isOfferedInSignup ?? true);
    expect(dialog.fields.descriptionDanish).toBe(type?.descriptionDanish ?? '');
    expect(dialog.fields.descriptionEnglish).toBe(type?.descriptionEnglish ?? '');
    dialog.fields.nameEnglish = 'Falafel wrap';
    if (initialServing === null) dialog.changeServing(lunch.id);
    await dialog.save();
    expect(saveType).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({
        nameEnglish: 'Falafel wrap',
        isOfferedInSignup: type?.isOfferedInSignup ?? true,
        descriptionDanish: type?.descriptionDanish ?? '',
        descriptionEnglish: type?.descriptionEnglish ?? '',
        mealPeriod: 'Lunch',
        servingId: initialServing ?? lunch.id,
      }),
      type?.id ?? null,
    );
    expect(close).toHaveBeenCalledWith(dish);
  },
);
