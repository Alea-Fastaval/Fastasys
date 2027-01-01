import {
  Button,
  Card,
  ConfirmAction,
  Dialogs,
  dialogProviders,
  Notifications,
  Select,
  SelectChoice,
  SelectGroup,
  Table,
} from '@shared/components';
import { Input } from '../../../shared/components/input/input';
import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { formatDkk } from '@shared/utils';
import { FoodType } from '@shared/types';
import { FoodApi, FoodCount, FoodOffer, FoodParticipant, FoodPortion, FoodServing, foodError } from './food-api';
import { CreateServingDialog } from './create-serving-dialog';
import { FoodTypeDialog, FoodTypeDialogData } from './food-type-dialog';
import { dishLabel, formatServingDate, groupServingsByDay } from './food-labels';

type Section = 'servings' | 'orders' | 'market';

interface OrderChoice {
  serving: FoodServing;
  foodTypeId: number;
}

@Component({
  selector: 'app-food',
  imports: [
    ConfirmAction,
    Table,
    Input,
    Select,
    SelectChoice,
    SelectGroup,
    Button,
    Card,
    DatePipe,
    FormsModule,
    NgTemplateOutlet,
    TranslatePipe,
  ],
  providers: dialogProviders,
  templateUrl: './food.html',
  styleUrl: './food.scss',
})
export class FoodComponent implements OnInit {
  private readonly api = inject(FoodApi);
  private readonly auth = inject(AuthService);
  private readonly translation = inject(TranslationService);
  protected priceText(amount: number): string {
    return formatDkk(amount, this.translation.currentLang());
  }
  private readonly dialog = inject(Dialogs);
  private readonly notification = inject(Notifications);
  private pendingOffer: FoodPortion | null = null;

  readonly canEdit = this.auth.hasPrivilege('food_edit');
  readonly canOrder = this.auth.hasPrivilege('food_participant_edit');
  readonly canView = this.auth.hasPrivilege('food_view') || this.canEdit || this.canOrder;
  readonly canTrade = this.auth.hasPrivilege('food_marketplace_edit');
  readonly canViewMarket = this.canTrade || this.auth.hasPrivilege('food_marketplace_view');
  readonly sections: Section[] = [
    ...(this.canView ? (['servings'] as const) : []),
    ...(this.canOrder ? (['orders'] as const) : []),
    ...(this.canViewMarket ? (['market'] as const) : []),
  ];
  readonly section = signal<Section>(this.sections[0] ?? 'servings');

  readonly types = signal<FoodType[]>([]);
  readonly servings = signal<FoodServing[]>([]);
  readonly servingsByDay = computed(() => groupServingsByDay(this.servings()));
  readonly weekday = computed(
    () => new Intl.DateTimeFormat(this.translation.currentLang(), { weekday: 'long', timeZone: 'UTC' }),
  );
  readonly typesById = computed(() => new Map(this.types().map(type => [type.id, type])));
  readonly unassignedTypes = computed(() => {
    const assigned = new Set(this.servings().flatMap(serving => serving.foodTypeIds));
    return this.types().filter(type => !assigned.has(type.id));
  });
  readonly orderChoices = computed(() =>
    this.servings().flatMap(serving =>
      [...serving.foodTypeIds]
        .sort((a, b) => this.dishName(a).localeCompare(this.dishName(b)))
        .map(foodTypeId => ({ serving, foodTypeId })),
    ),
  );
  readonly counts = signal<Map<string, FoodCount> | null>(null);
  readonly offers = signal<FoodOffer[]>([]);
  readonly servingId = signal<number | null>(null);
  readonly selectedServing = computed(() => this.servings().find(serving => serving.id === this.servingId()));
  readonly busy = signal(false);
  readonly servingsLoaded = signal(false);

  orderParticipant: number | null = null;
  orderDish: OrderChoice | null = null;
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
      this.servingsLoaded.set(true);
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

  public weekdayName(date: string): string {
    return this.weekday().format(new Date(date));
  }

  public dietKey(id: number): string {
    const diet = this.types().find(type => type.id === id)?.diet;
    return diet ? 'foodManagement.diets.' + diet : 'foodManagement.unclassified';
  }

  public openTypeDialog(type: FoodType | null = null, initialServingId?: number): void {
    this.dialog
      .open<FoodTypeDialog, FoodTypeDialogData, FoodType>({
        content: FoodTypeDialog,
        data: { type, servings: this.servings(), initialServingId },
        title: this.translation.translate(type ? 'foodManagement.editType' : 'foodManagement.addType'),
        canClose: dialog => !dialog.saving(),
      })
      .afterClose.subscribe(savedType => {
        if (!savedType) return;
        void this.run(async () => {
          this.types.update(types => [...types.filter(item => item.id !== savedType.id), savedType]);
          this.setServings(await this.api.servings());
          this.notifySuccess('typeSaved');
        });
      });
  }

  public deleteType(type: FoodType): void {
    void this.run(async () => {
      await this.api.deleteType(type.id);
      this.types.update(types => types.filter(item => item.id !== type.id));
      this.setServings(
        this.servings().map(serving => ({
          ...serving,
          foodTypeIds: serving.foodTypeIds.filter(id => id !== type.id),
        })),
      );
      this.notifySuccess('typeDeleted');
    });
  }

  public servingDate(date: string): string {
    return formatServingDate(date, this.translation.currentLang());
  }

  public openServingDialog(existing: FoodServing | null = null): void {
    this.dialog
      .open<CreateServingDialog, FoodServing | null, FoodServing>({
        content: CreateServingDialog,
        data: existing,
        title: this.translation.translate(existing ? 'foodManagement.editServing' : 'foodManagement.addServing'),
        canClose: dialog => !dialog.saving(),
      })
      .afterClose.subscribe(serving => {
        if (!serving) return;
        this.setServings([...this.servings().filter(s => s.id !== serving.id), serving]);
        this.notifySuccess(existing ? 'servingUpdated' : 'servingSaved');
      });
  }

  public deleteServing(serving: FoodServing): void {
    void this.run(async () => {
      await this.api.deleteServing(serving.id);
      this.setServings(this.servings().filter(item => item.id !== serving.id));
      this.notifySuccess('servingDeleted');
    });
  }

  public setOrder(): void {
    const { orderParticipant, orderDish, quantity } = this;
    if (!orderParticipant || !orderDish || quantity === null || !Number.isInteger(quantity) || quantity < 0) return;
    void this.run(async () => {
      await this.api.setOrder(orderDish.serving.id, orderParticipant, orderDish.foodTypeId, quantity);
      this.notifySuccess('orderSaved');
    });
  }

  public sameOrderChoice(a: OrderChoice | null, b: OrderChoice | null): boolean {
    return a === b || (!!a && !!b && a.serving.id === b.serving.id && a.foodTypeId === b.foodTypeId);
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
      this.notifySuccess('offerSaved');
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
      this.notifySuccess('transferred');
      this.resetInputs();
      await this.loadServing();
    });
  }

  public cancel(offerId: string): void {
    const serving = this.servingId();
    if (!serving) return;
    void this.run(async () => {
      await this.api.cancelOffer(serving, offerId);
      this.notifySuccess('offerCancelled');
      this.resetInputs();
      await this.loadServing();
    });
  }

  public dishDescription(id: number): string {
    const type = this.typesById().get(id);
    return (
      (this.translation.currentLang() === 'da'
        ? type?.descriptionDanish || type?.descriptionEnglish
        : type?.descriptionEnglish || type?.descriptionDanish) ?? ''
    );
  }

  public dishName(id: number, includeDiet = false): string {
    const type = this.typesById().get(id);
    return type ? dishLabel(type, this.translation, includeDiet) : String(id);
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
    this.offers.set([]);
    const serving = this.servingId();
    if (this.section() === 'servings') {
      this.counts.set(null);
      const counts = await this.api.counts();
      this.counts.set(new Map(counts.map(row => [row.date.slice(0, 10) + ':' + row.foodTypeId, row])));
    }
    if (this.section() === 'market' && serving) this.offers.set(await this.api.offers(serving));
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await action();
    } catch (error) {
      this.notification.error(this.translation.translate(foodError(error)));
    } finally {
      this.busy.set(false);
    }
  }

  private notifySuccess(message: string): void {
    this.notification.success(this.translation.translate('foodManagement.' + message));
  }
}
