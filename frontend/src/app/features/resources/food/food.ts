import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { FoodType } from '@shared/types';
import {
  FoodApi,
  FoodCount,
  FoodOffer,
  FoodParticipant,
  FoodPortion,
  FoodServing,
  FoodTypeFields,
  ServingFields,
  foodDiets,
  foodError,
  mealPeriods,
} from './food-api';

type Section = 'types' | 'servings' | 'market';

const blankType = (): FoodTypeFields => ({
  name: '',
  nameEnglish: '',
  price: null,
  mealPeriod: null,
  diet: 'Standard',
  servingIds: [],
});

@Component({
  selector: 'app-food',
  imports: [
    Card,
    CurrencyPipe,
    DatePipe,
    FormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatSelectModule,
    TranslatePipe,
  ],
  templateUrl: './food.html',
  styleUrl: './food.scss',
})
export class FoodComponent implements OnInit {
  private readonly api = inject(FoodApi);
  private readonly auth = inject(AuthService);
  private readonly lang = inject(TranslationService).currentLang;
  private pendingOffer: FoodPortion | null = null;

  readonly canEdit = this.auth.hasPrivilege('food_edit');
  readonly canOrder = this.auth.hasPrivilege('food_participant_edit');
  readonly canView = this.auth.hasPrivilege('food_view') || this.canEdit || this.canOrder;
  readonly canTrade = this.auth.hasPrivilege('food_marketplace_edit');
  readonly canViewMarket = this.canTrade || this.auth.hasPrivilege('food_marketplace_view');
  readonly sections: Section[] = [
    ...(this.canView ? (['servings', 'types'] as const) : []),
    ...(this.canViewMarket ? (['market'] as const) : []),
  ];
  readonly section = signal<Section>(this.sections[0] ?? 'types');

  readonly periods = mealPeriods;
  readonly diets = foodDiets;
  readonly types = signal<FoodType[]>([]);
  readonly servings = signal<FoodServing[]>([]);
  readonly servingsByDay = computed(() => {
    const groups = new Map<string, FoodServing[]>();
    for (const serving of this.servings()) {
      const group = groups.get(serving.date) ?? [];
      group.push(serving);
      groups.set(serving.date, group);
    }
    return [...groups];
  });
  readonly counts = signal<FoodCount[]>([]);
  readonly offers = signal<FoodOffer[]>([]);
  readonly servingId = signal<number | null>(null);
  readonly selectedServing = computed(() => this.servings().find(serving => serving.id === this.servingId()));
  readonly busy = signal(false);
  readonly actionError = signal<string | null>(null);
  readonly saved = signal<string | null>(null);

  typeFields = blankType();
  editingType: number | null = null;
  servingFields: ServingFields = { date: '', mealPeriod: 'Breakfast', startsAt: '', endsAt: '' };
  orderParticipant: number | null = null;
  orderDish: number | null = null;
  quantity: number | null = 1;
  sellerNumber = '';
  readonly seller = signal<FoodParticipant | null>(null);
  offerDish: number | null = null;
  buyerNumber: number | null = null;
  selectedOffer: string | null = null;
  readonly groups = computed(() => {
    const groups = new Map<number, FoodOffer[]>();
    for (const offer of this.offers()) {
      const group = groups.get(offer.foodTypeId) ?? [];
      group.push(offer);
      groups.set(offer.foodTypeId, group);
    }
    return [...groups.entries()].sort(([a], [b]) => this.dishName(a).localeCompare(this.dishName(b)));
  });

  ngOnInit(): void {
    if (this.sections.length === 0) return;
    void this.run(async () => {
      const [types, servings] = await Promise.all([this.api.types(), this.api.servings()]);
      this.types.set(types);
      this.setServings(servings);
      await this.loadServing();
    });
  }

  public selectSection(section: Section): void {
    this.section.set(section);
    this.resetInputs();
    void this.run(() => this.loadServing());
  }

  public selectServing(id: number | null): void {
    this.servingId.set(id);
    this.resetInputs();
    void this.run(() => this.loadServing());
  }

  public editType(type: FoodType): void {
    this.editingType = type.id;
    this.typeFields = {
      name: type.name,
      nameEnglish: type.nameEnglish,
      mealPeriod: type.mealPeriod,
      diet: type.diet,
      price: type.price,
      servingIds: this.servingsForType(type.id).map(serving => serving.id),
    };
    this.saved.set(null);
    this.actionError.set(null);
  }

  public resetType(): void {
    this.editingType = null;
    this.typeFields = blankType();
  }

  public saveType(): void {
    void this.run(async () => {
      const type = await this.api.saveType(this.typeFields, this.editingType);
      this.types.update(types =>
        [...types.filter(item => item.id !== type.id), type].sort((a, b) => a.name.localeCompare(b.name)),
      );
      this.resetType();
      this.saved.set('typeSaved');
      this.setServings(await this.api.servings());
    });
  }

  public changeTypeServings(ids: number[]): void {
    this.typeFields.servingIds = ids;
    this.typeFields.mealPeriod = this.selectedTypeServings[0]?.mealPeriod ?? null;
  }

  public get selectedTypeServings(): FoodServing[] {
    return this.servings().filter(serving => this.typeFields.servingIds.includes(serving.id));
  }

  public servingsForType(id: number): FoodServing[] {
    return this.servings().filter(serving => serving.foodTypeIds.includes(id));
  }

  public servingDate(date: string): string {
    return new Intl.DateTimeFormat(this.lang(), { dateStyle: 'full', timeZone: 'UTC' }).format(new Date(date));
  }

  public createServing(): void {
    void this.run(async () => {
      const serving = await this.api.createServing(this.servingFields);
      this.setServings([...this.servings(), serving]);
      this.servingId.set(serving.id);
      this.resetInputs();
      this.saved.set('servingSaved');
      await this.loadServing();
    });
  }

  public setOrder(): void {
    const serving = this.servingId();
    const { orderParticipant, orderDish, quantity } = this;
    if (!serving || !orderParticipant || !orderDish || quantity === null) return;
    void this.run(async () => {
      await this.api.setOrder(serving, orderParticipant, orderDish, quantity);
      this.saved.set('orderSaved');
      await this.loadServing();
    });
  }

  public searchSeller(): void {
    const serving = this.servingId();
    if (!serving || !this.sellerNumber.trim()) return;
    this.offerDish = null;
    this.seller.set(null);
    void this.run(async () => this.setSeller(await this.api.participant(serving, this.sellerNumber.trim())));
  }

  public createOffer(): void {
    const serving = this.servingId();
    const seller = this.seller();
    const foodTypeId = this.offerDish;
    if (!serving || !seller || !foodTypeId) return;
    void this.run(async () => {
      if (this.pendingOffer?.participantId !== seller.id || this.pendingOffer.foodTypeId !== foodTypeId) {
        this.pendingOffer = { requestId: crypto.randomUUID(), participantId: seller.id, foodTypeId };
      }
      await this.api.offer(serving, this.pendingOffer);
      this.pendingOffer = null;
      this.seller.set(null);
      this.saved.set('offerSaved');
      await this.loadServing();
      this.setSeller(await this.api.participant(serving, String(seller.id)));
    });
  }

  public chooseOffer(id: string): void {
    this.selectedOffer = id;
    this.buyerNumber = null;
  }

  public transfer(): void {
    const serving = this.servingId();
    const { selectedOffer, buyerNumber } = this;
    if (!serving || !selectedOffer || !buyerNumber) return;
    void this.run(async () => {
      await this.api.transfer(serving, selectedOffer, buyerNumber);
      this.saved.set('transferred');
      this.resetInputs();
      await this.loadServing();
    });
  }

  public cancel(offerId: string): void {
    const serving = this.servingId();
    if (!serving) return;
    void this.run(async () => {
      await this.api.cancelOffer(serving, offerId);
      this.saved.set('offerCancelled');
      this.resetInputs();
      await this.loadServing();
    });
  }

  public dishName(id: number): string {
    const type = this.types().find(type => type.id === id);
    if (!type) return String(id);
    return this.lang() === 'en' ? type.nameEnglish || type.name : type.name;
  }

  private setServings(servings: FoodServing[]): void {
    servings.sort((a, b) => a.date.localeCompare(b.date) || a.startsAt.localeCompare(b.startsAt));
    this.servings.set(servings);
    const current = servings.find(serving => serving.isCurrent);
    this.servingId.set(current?.id ?? servings[0]?.id ?? null);
  }

  private setSeller(seller: FoodParticipant): void {
    this.seller.set(seller);
    const available = seller.orders.filter(order => order.remaining > 0);
    this.offerDish = available.length === 1 ? available[0].foodTypeId : null;
  }

  private resetInputs(): void {
    this.pendingOffer = null;
    this.orderDish = null;
    this.seller.set(null);
    this.sellerNumber = '';
    this.offerDish = null;
    this.selectedOffer = null;
    this.buyerNumber = null;
  }

  private async loadServing(): Promise<void> {
    this.counts.set([]);
    this.offers.set([]);
    const serving = this.servingId();
    if (!serving) return;
    if (this.section() === 'servings') this.counts.set(await this.api.counts(serving));
    if (this.section() === 'market') this.offers.set(await this.api.offers(serving));
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.saved.set(null);
    this.actionError.set(null);
    this.busy.set(true);
    try {
      await action();
    } catch (error) {
      this.actionError.set(foodError(error));
    } finally {
      this.busy.set(false);
    }
  }
}
