import { FoodApi } from '@features/resources/food/public-api';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable, forkJoin } from 'rxjs';
import {
  FoodDiet,
  MealPeriod,
  ParticipantFood,
  ParticipantFoodChoice,
  ParticipantFoodOrder,
  ParticipantTickets,
  ParticipantWear,
  ParticipantWearOrderFieldsDto,
  TicketTypeOption,
  UpdateParticipantFoodDto,
  UpdateParticipantTicketsDto,
  UpdateParticipantWearDto,
  WearAttribute,
  WearPriceOption,
  WearTypeOption,
} from '@shared/types';
import { Notifications, Button, Card, Input, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { Weekday, weekdayOfDate } from '@shared/utils';
import { TicketApi, ticketOptionText, translatedShortDay } from '@features/tickets/public-api';
import {
  AttributeChoice,
  WearOrderRow,
  WearApi,
  addOrder,
  allowedOptions,
  attributeChoices,
  fixChoices,
  kindKey,
  orderName,
  orderRowText,
  priceOptionText,
  sizeName,
} from '@features/wear/public-api';

// imwedit.js setupIndgang: "Tilføj" adds the chosen type unless it is already listed
export function addTicket(tickets: TicketTypeOption[], chosen: TicketTypeOption | undefined): TicketTypeOption[] {
  if (!chosen || tickets.some(t => t.id === chosen.id)) return tickets;
  return [...tickets, chosen];
}

// The participant's wear order as an editable row
export function toWearRow(order: ParticipantWear['orders'][number]): WearOrderRow {
  return {
    id: order.id,
    wearPriceId: order.wearPriceId,
    attributeIds: order.attributeIds,
    name: order.name,
    size: order.size,
    categoryName: order.categoryName,
    unitPrice: order.unitPrice,
    amount: order.amount,
    isReceived: order.isReceived,
  };
}

// A kept order is sent with its id and amount, a new one with its price and attributes
export function toWearDto(row: WearOrderRow): ParticipantWearOrderFieldsDto {
  return row.id === null
    ? { id: null, wearPriceId: row.wearPriceId, attributeIds: row.attributeIds, amount: row.amount }
    : { id: row.id, wearPriceId: null, attributeIds: null, amount: row.amount };
}

// imwedit.js setupWear: the row "Tilføj" makes from the chosen wear, price, attributes and amount
export function newWearRow(
  type: WearTypeOption,
  price: WearPriceOption,
  attributes: WearAttribute[],
  amount: number,
): WearOrderRow {
  return {
    id: null,
    wearPriceId: price.id,
    attributeIds: attributes.map(a => a.id),
    name: orderName(type.nameDanish, attributes),
    size: sizeName(attributes),
    categoryName: price.categoryName,
    unitPrice: price.price,
    amount,
    isReceived: false,
  };
}

// The words a dish on a day is shown with
export interface FoodTexts {
  // The short name of a day, e.g. "Tor"
  shortDay: (weekday: Weekday) => string;
  // e.g. "Aftensmad"
  meal: (period: MealPeriod) => string;
  // e.g. "Vegetarisk"; null is a dish without a diet
  diet: (diet: FoodDiet | null) => string;
  isEnglish: boolean;
}

// A dish on a day, e.g. "Tor · Aftensmad · Lasagne (Vegetarisk)": the day like the Indgang/Mad box and this page's
// tickets, then the meal and the dish like main's food page (dishLabel). A dish without a meal leaves the meal out.
export function foodText(food: ParticipantFoodChoice, texts: FoodTexts): string {
  const name = texts.isEnglish ? food.nameEnglish || food.nameDanish : food.nameDanish;
  return [
    texts.shortDay(weekdayOfDate(food.date)),
    ...(food.mealPeriod ? [texts.meal(food.mealPeriod)] : []),
    `${name} (${texts.diet(food.diet)})`,
  ].join(' · ');
}

// A dish on a day is one order; this is its key in the select and the list
export function foodKey(food: ParticipantFoodChoice): string {
  return `${food.foodTypeId}:${food.date}`;
}

// imwedit.js setupMad: "Tilføj" adds the chosen dish unless it is already listed. Main's orders have portions; a new
// row starts at 1 (agreed 2026-12-13).
export function addFood(
  rows: ParticipantFoodOrder[],
  chosen: ParticipantFoodChoice | undefined,
): ParticipantFoodOrder[] {
  if (!chosen || rows.some(row => foodKey(row) === foodKey(chosen))) return rows;
  return [...rows, { ...chosen, quantity: 1, allocated: 0 }];
}

// A row's portions can't go below what is handed out or offered on the food marketplace, and never below 1 ("Slet"
// removes the row)
export function minimumPortions(row: ParticipantFoodOrder): number {
  return Math.max(1, row.allocated);
}

export function isPortionsValid(row: ParticipantFoodOrder): boolean {
  return Number.isInteger(row.quantity) && row.quantity >= minimumPortions(row);
}

// The previous system's "Rediger indgang, mad og wear" (deltager/updatemadwear/:id:, the "Ret/slet" link of the Indgang/Mad and
// Wear boxes). Indgang: pick a ticket type and "Tilføj" it. Mad: pick a dish on a day and "Tilføj" it; each row has its
// portions (main's food orders). Wear: pick a wear type, one of its prices (any category, as in the previous system), an attribute
// of each kind and Antal, and "Tilføj" it; the same wear, price and attributes add to the row already listed. "Slet"
// removes a row, and "Opdater" saves the lists. Each part is shown to the users who may change it
// (entrance_participant_edit, food_participant_edit, wear_participant_edit). The Mad part was left out from 2026-12-05
// (when main's food model came in) until 2026-12-13, when it came back with the previous system's title.
@Component({
  selector: 'app-participant-entrance-food-wear',
  imports: [Select, SelectChoice, Button, Input, FormsModule, Card, TranslatePipe],
  templateUrl: './participant-entrance-food-wear.html',
  styleUrl: './participant-entrance-food-wear.scss',
})
export class ParticipantEntranceFoodWearComponent implements OnInit {
  private readonly wearApi = inject(WearApi);
  private readonly ticketApi = inject(TicketApi);
  private readonly foodApi = inject(FoodApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly notifications = inject(Notifications);
  private readonly auth = inject(AuthService);
  private readonly translation = inject(TranslationService);
  private readonly shortDay = translatedShortDay(this.translation);

  public readonly participantId = Number(this.route.snapshot.paramMap.get('id'));
  public readonly mayEditTickets = this.auth.hasPrivilege('entrance_participant_edit');
  public readonly mayEditFood = this.auth.hasPrivilege('food_participant_edit');
  public readonly mayEditWear = this.auth.hasPrivilege('wear_participant_edit');
  public readonly ticketsPage = signal<ParticipantTickets | null>(null);
  public readonly tickets = signal<TicketTypeOption[]>([]);
  public readonly foodPage = signal<ParticipantFood | null>(null);
  public readonly foodRows = signal<ParticipantFoodOrder[]>([]);
  public readonly wearPage = signal<ParticipantWear | null>(null);
  public readonly wearRows = signal<WearOrderRow[]>([]);
  public readonly notFound = signal(false);
  public readonly busy = signal(false);
  public readonly kindKey = kindKey;
  public priceOptionText(price: Parameters<typeof priceOptionText>[0]): string {
    return priceOptionText(price, this.translation.currentLang());
  }
  public readonly foodKey = foodKey;
  public readonly minimumPortions = minimumPortions;

  // The ticket select starts on the first type, like the previous system's; the food and wear selects start on "Vælg"
  public chosenTicketId: number | null = null;
  // foodKey of the chosen dish on a day
  public chosenFoodKey: string | null = null;
  public chosenWearTypeId: number | null = null;
  public chosenPriceId: number | null = null;
  // The choice of each attribute select (see wearChoices)
  public chosenAttributeIds: (number | null)[] = [];
  // The previous system's Antal starts at 0
  public wearAmount: number | null = 0;

  public ngOnInit(): void {
    if (this.mayEditTickets) {
      this.ticketApi.participantTickets(this.participantId).subscribe({
        next: page => {
          this.ticketsPage.set(page);
          this.tickets.set(page.tickets);
          this.chosenTicketId = page.ticketTypes.find(t => !this.isJuniorAdmission(t))?.id ?? null;
        },
        error: () => this.notFound.set(true),
      });
    }
    if (this.mayEditFood) {
      this.foodApi.participantOrders(this.participantId).subscribe({
        next: page => {
          this.foodPage.set(page);
          this.foodRows.set(page.orders);
        },
        error: () => this.notFound.set(true),
      });
    }
    if (this.mayEditWear) {
      this.wearApi.participantOrders(this.participantId).subscribe({
        next: page => {
          this.wearPage.set(page);
          this.wearRows.set(page.orders.map(toWearRow));
        },
        error: () => this.notFound.set(true),
      });
    }
  }

  // The page is shown when every part the user may change has loaded
  public isLoaded(): boolean {
    return (
      (this.mayEditTickets || this.mayEditFood || this.mayEditWear) &&
      (!this.mayEditTickets || this.ticketsPage() !== null) &&
      (!this.mayEditFood || this.foodPage() !== null) &&
      (!this.mayEditWear || this.wearPage() !== null)
    );
  }

  public ticketText(option: TicketTypeOption): string {
    return ticketOptionText(option, this.shortDay, this.translation.translate('tickets.partout'));
  }

  public isJuniorAdmission(ticket: TicketTypeOption): boolean {
    return ticket.kind === 'Junior' || ticket.kind === 'JuniorReserve';
  }

  public addTicket(): void {
    const chosen = this.ticketsPage()?.ticketTypes.find(
      t => t.id === this.chosenTicketId && !this.isJuniorAdmission(t),
    );
    this.tickets.update(tickets => addTicket(tickets, chosen));
  }

  public removeTicket(ticket: TicketTypeOption): void {
    if (this.isJuniorAdmission(ticket)) return;
    this.tickets.update(tickets => tickets.filter(t => t !== ticket));
  }

  public foodText(food: ParticipantFoodChoice): string {
    return foodText(food, {
      shortDay: this.shortDay,
      meal: period => this.translation.translate(`foodManagement.periods.${period}`),
      diet: diet => this.translation.translate(diet ? `foodManagement.diets.${diet}` : 'foodManagement.unclassified'),
      isEnglish: this.translation.currentLang() === 'en',
    });
  }

  public addFood(): void {
    const chosen = this.foodPage()?.choices.find(choice => foodKey(choice) === this.chosenFoodKey);
    this.foodRows.update(rows => addFood(rows, chosen));
  }

  // "Slet": a row with portions handed out or offered on the food marketplace stays (its button is disabled)
  public removeFood(row: ParticipantFoodOrder): void {
    if (row.allocated > 0) return;
    this.foodRows.update(rows => rows.filter(r => r !== row));
  }

  // An emptied field is kept as NaN, which isPortionsValid refuses
  public setPortions(row: ParticipantFoodOrder, quantity: number | null): void {
    const portions = quantity === null ? Number.NaN : Number(quantity);
    this.foodRows.update(rows => rows.map(r => (r === row ? { ...r, quantity: portions } : r)));
  }

  // Whether a row has portions handed out or offered; the page then says why it can't go lower
  public hasAllocatedFood(): boolean {
    return this.foodRows().some(row => row.allocated > 0);
  }

  // "Opdater" waits until every row's portions are valid
  public isFoodValid(): boolean {
    return this.foodRows().every(isPortionsValid);
  }

  public chosenWearType(): WearTypeOption | undefined {
    return this.wearPage()?.wearTypes.find(w => w.id === this.chosenWearTypeId);
  }

  // The attribute selects of the chosen wear type
  public wearChoices(): AttributeChoice[] {
    const type = this.chosenWearType();
    return type ? attributeChoices(type.variants) : [];
  }

  // The options a select shows; the others don't fit the choices before it (imwedit.js hid them)
  public attributeOptions(index: number): AttributeChoice['options'] {
    return allowedOptions(this.wearChoices(), this.chosenAttributeIds, index);
  }

  // Choosing another wear type fills the price select and the attribute selects anew, each on its first option, like
  // the browser did with the previous system's
  public wearTypeChanged(): void {
    this.chosenPriceId = this.chosenWearType()?.prices[0]?.id ?? null;
    this.chosenAttributeIds = fixChoices(this.wearChoices(), []);
  }

  public attributeChanged(): void {
    this.chosenAttributeIds = fixChoices(this.wearChoices(), this.chosenAttributeIds);
  }

  public wearRowText(row: WearOrderRow): string {
    return orderRowText(
      row,
      {
        pieces: this.translation.translate('participants.wear.pieces'),
        size: this.translation.translate('participants.wear.size'),
      },
      this.translation.currentLang(),
    );
  }

  // imwedit.js "Tilføj": nothing happens without a price
  public addWear(): void {
    const type = this.chosenWearType();
    const price = type?.prices.find(p => p.id === this.chosenPriceId);
    if (!type || !price) return;

    const attributes = this.wearChoices()
      .map((choice, index) => choice.options.find(o => o.attribute.id === this.chosenAttributeIds[index])?.attribute)
      .filter(attribute => attribute !== undefined);
    const row = newWearRow(type, price, attributes, Number(this.wearAmount));
    this.wearRows.update(rows => addOrder(rows, row));
  }

  public removeWear(row: WearOrderRow): void {
    this.wearRows.update(rows => rows.filter(r => r !== row));
  }

  // The previous system goes back to the participant with "Deltageren blev opdateret." or "Kunne ikke opdatere deltageren."
  public submit(): void {
    const requests: Observable<unknown>[] = [];
    if (this.ticketsPage()) {
      const dto: UpdateParticipantTicketsDto = { ticketTypeIds: this.tickets().map(t => t.id) };
      requests.push(this.ticketApi.updateParticipantTickets(this.participantId, dto));
    }
    if (this.foodPage()) {
      if (!this.isFoodValid()) return;
      const dto: UpdateParticipantFoodDto = {
        orders: this.foodRows().map(row => ({ foodTypeId: row.foodTypeId, date: row.date, quantity: row.quantity })),
      };
      requests.push(this.foodApi.updateParticipantOrders(this.participantId, dto));
    }
    if (this.wearPage()) {
      const dto: UpdateParticipantWearDto = { orders: this.wearRows().map(toWearDto) };
      requests.push(this.wearApi.updateParticipantOrders(this.participantId, dto));
    }
    if (requests.length === 0) return;

    this.busy.set(true);
    forkJoin(requests).subscribe({
      next: () => this.backToParticipant('success', 'updated'),
      error: () => this.backToParticipant('error', 'entranceFoodWearUpdateFailed'),
    });
  }

  private backToParticipant(type: 'success' | 'error', key: string): void {
    this.notifications.showTranslated(type, 'participants.messages.' + key);
    void this.router.navigate(['/participants', this.participantId]);
  }
}
