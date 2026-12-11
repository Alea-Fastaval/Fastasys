import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { AuthService, TranslationService } from '@shared/services';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { FoodApi, FoodParticipant } from './food-api';
import { FoodPickupComponent } from './food-pickup';

describe('Food pickup', () => {
  const person: FoodParticipant = {
    id: 42,
    name: 'Test Participant',
    orders: [
      { foodTypeId: 11, ordered: 2, handedOut: 0, offered: 0, remaining: 2 },
      { foodTypeId: 12, ordered: 1, handedOut: 0, offered: 0, remaining: 1 },
    ],
  };
  let fixture: ComponentFixture<FoodPickupComponent>;
  let api: {
    participant: ReturnType<typeof vi.fn>;
    handOut: ReturnType<typeof vi.fn>;
    undo: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    api = {
      participant: vi.fn().mockResolvedValue(person),
      handOut: vi.fn().mockResolvedValue({ id: 'one-portion' }),
      undo: vi.fn().mockResolvedValue(undefined),
    };
    await TestBed.configureTestingModule({
      imports: [FoodPickupComponent],
      providers: [
        { provide: AuthService, useValue: { hasPrivilege: () => true } },
        {
          provide: TranslationService,
          useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
        },
        {
          provide: FoodApi,
          useValue: {
            ...api,
            types: vi.fn().mockResolvedValue([
              { id: 11, name: 'Kylling', nameEnglish: 'Chicken sandwich' },
              { id: 12, name: 'Falafel', nameEnglish: 'Falafel sandwich' },
            ]),
            servings: vi.fn().mockResolvedValue([
              {
                id: 8,
                date: '2037-03-26',
                mealPeriod: 'Lunch',
                startsAt: '12:00:00',
                endsAt: '14:00:00',
                isCurrent: true,
                foodTypeIds: [11, 12],
              },
            ]),
          },
        },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(FoodPickupComponent);
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('requires a choice among ordered dishes and undoes the exact recorded portion', async () => {
    const component = fixture.componentInstance;
    expect(component.servingId()).toBe(8);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.current-serving')?.textContent).toContain(
      'foodManagement.currentServing',
    );
    component.changeLookup('42');
    component.search();
    await fixture.whenStable();
    fixture.detectChanges();
    const html = fixture.nativeElement as HTMLElement;
    expect(html.textContent).toContain('Chicken sandwich');
    expect(html.textContent).toContain('Falafel sandwich');
    expect(component.dish()).toBeNull();
    component.handOut();
    expect(api.handOut).not.toHaveBeenCalled();

    api.participant.mockResolvedValueOnce({
      ...person,
      orders: [{ ...person.orders[0], handedOut: 1, remaining: 1 }, person.orders[1]],
    });
    component.chooseDish(11);
    component.handOut();
    await fixture.whenStable();
    expect(api.handOut).toHaveBeenCalledExactlyOnceWith(
      8,
      expect.objectContaining({ participantId: 42, foodTypeId: 11, requestId: expect.any(String) }),
    );
    expect(component.available()[0].remaining).toBe(1);
    fixture.detectChanges();
    expect(html.querySelector('.pickup-order')?.textContent).toContain('Test Participant');
    expect(html.querySelector('.pickup-receipt [role="status"]')?.textContent).toContain('Chicken sandwich');

    component.undo();
    await fixture.whenStable();
    expect(api.undo).toHaveBeenCalledExactlyOnceWith(8, 'one-portion');
    expect(component.available()[0].remaining).toBe(2);
    fixture.detectChanges();
    expect(html.querySelector('.pickup-receipt')?.textContent).toContain('foodManagement.handoutUndone');
  });

  it('selects the only available dish for a fast handout', async () => {
    api.participant.mockResolvedValueOnce({ ...person, orders: [person.orders[0]] });
    const component = fixture.componentInstance;
    component.changeLookup('42');
    component.search();
    await fixture.whenStable();
    expect(component.dish()).toBe(11);
  });
});
