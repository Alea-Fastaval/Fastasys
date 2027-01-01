import { selectLabel } from '@shared/components/select/select.testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  ParticipantFood,
  ParticipantFoodChoice,
  ParticipantTickets,
  ParticipantWear,
  TicketTypeOption,
  WearAttribute,
} from '@shared/types';
import { AuthService } from '@shared/services';
import { Notifications } from '@shared/components';
import {
  FoodTexts,
  ParticipantEntranceFoodWearComponent,
  addFood,
  addTicket,
  foodText,
  isPortionsValid,
  minimumPortions,
  newWearRow,
  toWearDto,
} from './participant-entrance-food-wear';

const partout: TicketTypeOption = {
  id: 1,
  name: 'Indgang - Partout',
  day: '2027-03-24',
  kind: 'Entrance',
  isAllConvention: true,
};
const thursday: TicketTypeOption = {
  id: 2,
  name: 'Indgang - Enkelt',
  day: '2027-03-25',
  kind: 'Entrance',
  isAllConvention: false,
};
const party: TicketTypeOption = { id: 3, name: 'Ottofest', day: '2027-03-27', kind: 'Other', isAllConvention: false };

// A T-shirt with variant 0 = Herre/Dame, Sort, S/M and variant 1 = Herre, Hvid, L; a cap without variants
const herre: WearAttribute = { id: 101, kind: 'Model', nameDanish: 'Herre', nameEnglish: '', position: 1 };
const dame: WearAttribute = { id: 102, kind: 'Model', nameDanish: 'Dame', nameEnglish: '', position: 2 };
const sort: WearAttribute = { id: 111, kind: 'Color', nameDanish: 'Sort', nameEnglish: '', position: 1 };
const hvid: WearAttribute = { id: 112, kind: 'Color', nameDanish: 'Hvid', nameEnglish: '', position: 2 };
const s: WearAttribute = { id: 12, kind: 'Size', nameDanish: 'S', nameEnglish: '', position: 12 };
const m: WearAttribute = { id: 13, kind: 'Size', nameDanish: 'M', nameEnglish: '', position: 13 };
const l: WearAttribute = { id: 14, kind: 'Size', nameDanish: 'L', nameEnglish: '', position: 14 };
const wearPage: ParticipantWear = {
  participantId: 7,
  orders: [
    {
      id: 5,
      wearTypeId: 1,
      wearPriceId: 1,
      attributeIds: [101, 111, 13],
      name: 'T-shirt-Herre-Sort',
      size: 'M',
      categoryName: 'Deltager',
      unitPrice: 150,
      amount: 1,
      isReceived: true,
    },
  ],
  wearTypes: [
    { id: 2, nameDanish: 'Kasket', prices: [{ id: 3, categoryName: 'Deltager', price: 80 }], variants: [] },
    {
      id: 1,
      nameDanish: 'T-shirt',
      prices: [
        { id: 1, categoryName: 'Deltager', price: 150 },
        { id: 2, categoryName: 'Arrangør', price: 100 },
      ],
      variants: [
        [herre, dame, sort, s, m],
        [herre, hvid, l],
      ],
    },
  ],
};

describe('the wear rows (imwedit.js setupWear)', () => {
  it('names a new row like the selects, and sends a kept order with its id and amount only', () => {
    const row = newWearRow(wearPage.wearTypes[1], wearPage.wearTypes[1].prices[1], [dame, sort, s], 2);

    expect(row).toEqual({
      id: null,
      wearPriceId: 2,
      attributeIds: [102, 111, 12],
      name: 'T-shirt-Dame-Sort',
      size: 'S',
      categoryName: 'Arrangør',
      unitPrice: 100,
      amount: 2,
      isReceived: false,
    });
    expect(toWearDto(row)).toEqual({ id: null, wearPriceId: 2, attributeIds: [102, 111, 12], amount: 2 });
    expect(toWearDto({ ...row, id: 5 })).toEqual({ id: 5, wearPriceId: null, attributeIds: null, amount: 2 });
  });
});

describe('addTicket (imwedit.js setupIndgang)', () => {
  it('adds the chosen type unless it is already listed', () => {
    expect(addTicket([partout], thursday)).toEqual([partout, thursday]);
    expect(addTicket([partout], partout)).toEqual([partout]);
    expect(addTicket([partout], undefined)).toEqual([partout]);
  });
});

// Main's food orders: Thursday's breakfast, Thursday's Lasagne (3 portions, 2 handed out) and Friday's sandwich
const breakfast: ParticipantFoodChoice = {
  foodTypeId: 10,
  date: '2027-03-25',
  nameDanish: 'Morgenmad',
  nameEnglish: '',
  mealPeriod: 'Breakfast',
  diet: null,
};
const lasagne: ParticipantFoodChoice = {
  foodTypeId: 11,
  date: '2027-03-25',
  nameDanish: 'Lasagne',
  nameEnglish: 'Lasagna',
  mealPeriod: 'Dinner',
  diet: 'Vegetarian',
};
const sandwich: ParticipantFoodChoice = {
  foodTypeId: 15,
  date: '2027-03-26',
  nameDanish: 'Sandwich',
  nameEnglish: 'Sandwich',
  mealPeriod: 'Lunch',
  diet: 'Vegan',
};
const foodPage: ParticipantFood = {
  participantId: 7,
  orders: [{ ...lasagne, quantity: 3, allocated: 2 }],
  choices: [breakfast, lasagne, sandwich],
};

describe('the food rows (imwedit.js setupMad, on main food orders)', () => {
  const danish: FoodTexts = {
    shortDay: weekday => (({ Thursday: 'Tor', Friday: 'Fre' }) as Record<string, string>)[weekday] ?? weekday,
    meal: period => ({ Breakfast: 'Morgenmad', Lunch: 'Frokost', Dinner: 'Aftensmad' })[period],
    diet: diet => (diet === 'Vegetarian' ? 'Vegetarisk' : (diet ?? 'Uklassificeret')),
    isEnglish: false,
  };

  it('shows a dish on a day with its day, meal and diet, and the Danish name when there is no English one', () => {
    expect(foodText(lasagne, danish)).toBe('Tor · Aftensmad · Lasagne (Vegetarisk)');
    expect(foodText(lasagne, { ...danish, isEnglish: true })).toBe('Tor · Aftensmad · Lasagna (Vegetarisk)');
    expect(foodText(breakfast, { ...danish, isEnglish: true })).toBe('Tor · Morgenmad · Morgenmad (Uklassificeret)');
    expect(foodText({ ...sandwich, mealPeriod: null }, danish)).toBe('Fre · Sandwich (Vegan)');
  });

  it('adds the chosen dish on a day with 1 portion, unless it is already listed', () => {
    const rows = [{ ...lasagne, quantity: 3, allocated: 2 }];

    expect(addFood(rows, sandwich)).toEqual([...rows, { ...sandwich, quantity: 1, allocated: 0 }]);
    expect(addFood(rows, lasagne)).toBe(rows);
    // The same dish on another day is another order
    expect(addFood(rows, { ...lasagne, date: '2027-03-26' })).toHaveLength(2);
    expect(addFood(rows, undefined)).toBe(rows);
  });

  it('keeps the portions at 1 or more and at least what is handed out or offered', () => {
    expect(minimumPortions({ ...sandwich, quantity: 1, allocated: 0 })).toBe(1);
    expect(minimumPortions({ ...lasagne, quantity: 3, allocated: 2 })).toBe(2);
    expect(isPortionsValid({ ...lasagne, quantity: 2, allocated: 2 })).toBe(true);
    expect(isPortionsValid({ ...lasagne, quantity: 1, allocated: 2 })).toBe(false);
    expect(isPortionsValid({ ...sandwich, quantity: 0, allocated: 0 })).toBe(false);
    expect(isPortionsValid({ ...sandwich, quantity: 1.5, allocated: 0 })).toBe(false);
    expect(isPortionsValid({ ...sandwich, quantity: Number.NaN, allocated: 0 })).toBe(false);
  });
});

describe('ParticipantEntranceFoodWearComponent', () => {
  let http: HttpTestingController;

  afterEach(() => http.verify());

  const ticketsPage: ParticipantTickets = {
    participantId: 7,
    tickets: [partout],
    ticketTypes: [partout, thursday, party],
  };
  // The user has the given privileges; each part loads only for the user who may change it
  const render = async (privileges: string[], found = true) => {
    await TestBed.configureTestingModule({
      imports: [ParticipantEntranceFoodWearComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: '7' }) } } },
      ],
    }).compileComponents();
    TestBed.inject(AuthService).currentUser.set({
      id: 1,
      username: 'info',
      email: '',
      firstName: '',
      lastName: '',
      roles: [],
      privileges,
    });
    http = TestBed.inject(HttpTestingController);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = TestBed.createComponent(ParticipantEntranceFoodWearComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    const notFound = { status: 404, statusText: 'Not found' };
    if (privileges.includes('entrance_participant_edit')) {
      const request = http.expectOne('/api/participants/7/tickets');
      if (found) request.flush(ticketsPage);
      else request.flush({}, notFound);
    }
    if (privileges.includes('food_participant_edit')) {
      const request = http.expectOne('/api/participants/7/food');
      if (found) request.flush(foodPage);
      else request.flush({}, notFound);
    }
    if (privileges.includes('wear_participant_edit')) {
      const request = http.expectOne('/api/participants/7/wear');
      if (found) request.flush(wearPage);
      else request.flush({}, notFound);
    }
    fixture.detectChanges();
    return {
      fixture,
      component: fixture.componentInstance,
      navigate,
      flash: vi.spyOn(TestBed.inject(Notifications), 'showTranslated').mockImplementation(() => undefined),
    };
  };

  const cells = (element: HTMLElement, selector: string) =>
    [...element.querySelectorAll(selector)].map(cell => cell.textContent?.replace(/\s+/g, ' ').trim());

  it('lists the tickets', async () => {
    const { fixture, component } = await render(['entrance_participant_edit']);
    const element = fixture.nativeElement as HTMLElement;

    expect(cells(element, '.ticket-list .ticket')).toEqual(['Indgang - Partout (tickets.partout)']);
    expect(component.ticketText(thursday)).toBe('Indgang - Enkelt (common.weekdaysShort.Thursday)');
    // The ticket select starts on the first type
    expect(component.chosenTicketId).toBe(1);
  });

  it('shows only the parts the user may change, Indgang, Mad and Wear in the previous system order', async () => {
    const { fixture } = await render(['wear_participant_edit', 'food_participant_edit']);
    const element = fixture.nativeElement as HTMLElement;

    // No request for tickets either (afterEach verifies that)
    expect(element.querySelector('section.entrance')).toBeNull();
    expect([...element.querySelectorAll('section')].map(section => section.className)).toEqual(['food', 'wear']);
  });

  it('lists the food orders; a row with portions handed out or offered keeps "Slet" disabled and says why', async () => {
    const { fixture, component } = await render(['food_participant_edit']);
    const element = fixture.nativeElement as HTMLElement;

    expect(cells(element, '.food-list .food-order')).toEqual([
      'common.weekdaysShort.Thursday · foodManagement.periods.Dinner · Lasagna (foodManagement.diets.Vegetarian)',
    ]);
    expect(element.querySelector<HTMLInputElement>('.food-list .portions input')?.min).toBe('2');
    expect(element.querySelector('.food-list .actions button')?.hasAttribute('disabled')).toBe(true);
    expect(element.querySelector('.allocated-food')?.textContent).toContain(
      'foodManagement.errors.orderAlreadyAllocated',
    );
    // The food select starts on "Vælg"
    expect(component.chosenFoodKey).toBeNull();

    component.removeFood(component.foodRows()[0]);
    expect(component.foodRows()).toHaveLength(1);
  });

  it('adds a dish, changes portions, removes a new row, and "Opdater" saves the food', async () => {
    const { fixture, component, navigate, flash } = await render(['food_participant_edit']);
    const element = fixture.nativeElement as HTMLElement;

    const foodSelect = element.querySelector('app-select[name="chosenFoodKey"]');
    const add = element.querySelector<HTMLButtonElement>('.add-food button');
    expect(add?.disabled).toBe(true);
    selectLabel(fixture, foodSelect, component.foodText(sandwich));
    expect(component.chosenFoodKey).toBe('15:2027-03-26');
    expect(add?.disabled).toBe(false);
    add?.click();
    fixture.detectChanges();
    component.chosenFoodKey = '10:2027-03-25';
    component.addFood();
    // Already listed: nothing is added
    component.chosenFoodKey = '11:2027-03-25';
    component.addFood();
    component.setPortions(component.foodRows()[1], 2);
    component.removeFood(component.foodRows()[2]);
    fixture.detectChanges();
    expect(cells(element, '.food-list .food-order')).toHaveLength(2);

    component.submit();
    const food = http.expectOne('/api/participants/7/food');
    expect(food.request.method).toBe('PUT');
    expect(food.request.body).toEqual({
      orders: [
        { foodTypeId: 11, date: '2027-03-25', quantity: 3 },
        { foodTypeId: 15, date: '2027-03-26', quantity: 2 },
      ],
    });
    food.flush(null);

    expect(flash).toHaveBeenLastCalledWith('success', 'participants.messages.updated');
    expect(navigate).toHaveBeenCalledWith(['/participants', 7]);
  });

  it('keeps "Opdater" disabled and sends nothing while a row has fewer portions than allowed', async () => {
    const { fixture, component } = await render(['food_participant_edit']);
    const element = fixture.nativeElement as HTMLElement;

    component.setPortions(component.foodRows()[0], 1);
    fixture.detectChanges();
    expect(element.querySelector('.form-actions button')?.hasAttribute('disabled')).toBe(true);

    component.setPortions(component.foodRows()[0], null);
    component.submit();
    // No request (afterEach verifies that)
    expect(component.isFoodValid()).toBe(false);
  });

  it('saves tickets, food and wear together', async () => {
    const { component, navigate } = await render([
      'entrance_participant_edit',
      'food_participant_edit',
      'wear_participant_edit',
    ]);

    component.submit();
    const requests = ['tickets', 'food', 'wear'].map(part => http.expectOne(`/api/participants/7/${part}`));
    expect(requests.map(request => request.request.method)).toEqual(['PUT', 'PUT', 'PUT']);
    requests.forEach(request => request.flush(null));

    expect(navigate).toHaveBeenCalledWith(['/participants', 7]);
  });

  it('adds and removes tickets, and "Opdater" saves the list', async () => {
    const { component, navigate, flash } = await render(['entrance_participant_edit']);

    component.chosenTicketId = 3;
    component.addTicket();
    component.removeTicket(partout);
    component.submit();

    const tickets = http.expectOne('/api/participants/7/tickets');
    expect(tickets.request.method).toBe('PUT');
    expect(tickets.request.body).toEqual({ ticketTypeIds: [3] });
    tickets.flush(null);

    expect(flash).toHaveBeenLastCalledWith('success', 'participants.messages.updated');
    expect(navigate).toHaveBeenCalledWith(['/participants', 7]);
  });

  it('goes back to the participant with "Kunne ikke opdatere deltageren." when saving fails', async () => {
    const { component, navigate, flash } = await render(['entrance_participant_edit']);

    component.submit();
    http.expectOne('/api/participants/7/tickets').flush({}, { status: 500, statusText: 'Server error' });

    expect(flash).toHaveBeenLastCalledWith('error', 'participants.messages.entranceFoodWearUpdateFailed');
    expect(navigate).toHaveBeenCalledWith(['/participants', 7]);
  });

  it('lists the wear orders, and a wear type fills the price and attribute selects', async () => {
    const { fixture, component } = await render(['wear_participant_edit']);
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('section.entrance')).toBeNull();
    expect(cells(element, '.wear-list .wear-order')).toEqual([
      '1 participants.wear.pieces T-shirt-Herre-Sort participants.wear.size M — (Deltager - DKK 150.00)',
    ]);
    expect(component.chosenWearTypeId).toBeNull();

    component.chosenWearTypeId = 1;
    component.wearTypeChanged();
    fixture.detectChanges();
    // The first price and the first attribute of each kind, as the browser chose in the previous system
    expect(component.chosenPriceId).toBe(1);
    expect(component.chosenAttributeIds).toEqual([101, 111, 12]);
    expect(element.querySelectorAll('.attribute-select').length).toBe(3);

    // Hvid is only in variant 1, so the size becomes L
    component.chosenAttributeIds = [101, 112, 12];
    component.attributeChanged();
    expect(component.chosenAttributeIds).toEqual([101, 112, 14]);
    expect(component.attributeOptions(2).map(o => o.attribute.nameDanish)).toEqual(['L']);
  });

  it('adds to a listed row or adds a new one, keeps Udleveret on kept orders, and "Opdater" saves the wear', async () => {
    const { component, navigate, flash } = await render(['wear_participant_edit']);

    component.chosenWearTypeId = 1;
    component.wearTypeChanged();
    component.chosenAttributeIds = [101, 111, 13];
    component.attributeChanged();
    component.wearAmount = 2;
    component.addWear();
    component.chosenWearTypeId = 2;
    component.wearTypeChanged();
    component.wearAmount = 1;
    component.addWear();
    // The previous system's Antal starts at 0; nothing is added without an amount
    component.wearAmount = 0;
    component.addWear();
    expect(component.wearRows().map(r => [r.id, r.name, r.amount, r.isReceived])).toEqual([
      [5, 'T-shirt-Herre-Sort', 3, true],
      [null, 'Kasket', 1, false],
    ]);

    component.submit();
    const wear = http.expectOne('/api/participants/7/wear');
    expect(wear.request.method).toBe('PUT');
    expect(wear.request.body).toEqual({
      orders: [
        { id: 5, wearPriceId: null, attributeIds: null, amount: 3 },
        { id: null, wearPriceId: 3, attributeIds: [], amount: 1 },
      ],
    });
    wear.flush(null);

    expect(flash).toHaveBeenLastCalledWith('success', 'participants.messages.updated');
    expect(navigate).toHaveBeenCalledWith(['/participants', 7]);
  });

  it('removes a wear row with "Slet"', async () => {
    const { component } = await render(['wear_participant_edit']);

    component.removeWear(component.wearRows()[0]);

    expect(component.wearRows()).toEqual([]);
  });

  it('says so for an unknown participant', async () => {
    const { fixture } = await render(['entrance_participant_edit'], false);

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('participants.messages.notFound');
  });
});
