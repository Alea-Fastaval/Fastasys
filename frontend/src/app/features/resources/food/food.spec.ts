import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { NzNotificationService } from 'ng-zorro-antd/notification';
import { AuthService, TranslationService } from '@shared/services';
import { assert, describe, expect, it, vi } from 'vitest';
import { FoodComponent } from './food';
import { FoodApi, FoodServing } from './food-api';

describe('Participant food orders', () => {
  it('saves the selected date when the same dish is served on more than one day', async () => {
    const lunch: FoodServing = {
      id: 1,
      date: '2027-03-25',
      mealPeriod: 'Lunch',
      startsAt: '12:30:00',
      endsAt: '14:30:00',
      isCurrent: false,
      foodTypeIds: [9],
    };
    const setOrder = vi.fn().mockResolvedValue(null);
    const success = vi.fn();
    const labels: Record<string, string> = {
      'foodManagement.periods.Lunch': 'Lunch',
      'foodManagement.diets.Vegan': 'Vegan',
    };
    await TestBed.configureTestingModule({
      imports: [FoodComponent],
      providers: [
        { provide: NzNotificationService, useValue: { success } },
        { provide: AuthService, useValue: { hasPrivilege: (key: string) => key === 'food_participant_edit' } },
        {
          provide: TranslationService,
          useValue: {
            currentLang: signal('en'),
            translations: signal({}),
            translate: (key: string) => labels[key] ?? key,
          },
        },
        {
          provide: FoodApi,
          useValue: {
            types: vi.fn().mockResolvedValue([{ id: 9, nameEnglish: 'Falafel', diet: 'Vegan' }]),
            servings: vi.fn().mockResolvedValue([lunch, { ...lunch, id: 2, date: '2027-03-26' }]),
            counts: vi
              .fn()
              .mockResolvedValue([{ date: '2027-03-26T00:00:00Z', foodTypeId: 9, ordered: 7, handedOut: 2 }]),
            setOrder,
          },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(FoodComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    const page = fixture.componentInstance;
    const root = fixture.nativeElement as HTMLElement;
    await vi.waitFor(() => expect(page.busy()).toBe(false));
    fixture.detectChanges();
    expect(root.querySelector('select')).toBeNull();
    const days = root.querySelectorAll('nz-table tbody.ant-table-tbody');
    expect(days, root.textContent ?? '').toHaveLength(2);
    expect(days[0].textContent).toMatch(/Thursday.*Lunch.*Falafel.*Vegan.*0.*0/s);
    expect(days[1].textContent).toMatch(/Friday.*Lunch.*Falafel.*Vegan.*7.*2/s);
    expect(days[0].querySelectorAll('tr.ant-table-row')).toHaveLength(2);
    page.selectSection('orders');
    page.orderParticipant = 42;
    await fixture.whenStable();
    fixture.detectChanges();

    const menu = root.querySelector<HTMLSelectElement>('select[name="orderDish"]');
    assert(menu);
    expect(menu.options[2].textContent?.trim()).toBe('Friday · Lunch · Falafel (Vegan)');
    menu.selectedIndex = 2;
    menu.dispatchEvent(new Event('change'));
    page.setOrder();
    await fixture.whenStable();
    expect(setOrder).toHaveBeenCalledExactlyOnceWith(2, 42, 9, 1);
    expect(success).toHaveBeenCalledExactlyOnceWith('foodManagement.orderSaved', '');
  });
});
