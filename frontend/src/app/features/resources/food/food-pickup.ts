import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NotificationOutlet, Card, Input, Button, Select, SelectChoice, SelectGroup } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { FoodType } from '@shared/types';
import { FoodApi, FoodParticipant, FoodPortion, FoodServing, foodError } from './food-api';
import { dishLabel, formatServingDate, groupServingsByDay } from './food-labels';

interface Receipt {
  id: string;
  servingId: number;
  foodTypeId: number;
  participant: FoodParticipant;
}

@Component({
  selector: 'app-food-pickup',
  imports: [
    NotificationOutlet,
    Select,
    SelectChoice,
    SelectGroup,
    Card,
    DatePipe,
    FormsModule,
    Input,
    Button,
    TranslatePipe,
  ],
  templateUrl: './food-pickup.html',
  styleUrl: './food-pickup.scss',
})
export class FoodPickupComponent implements OnInit {
  private readonly api = inject(FoodApi);
  private readonly translation = inject(TranslationService);
  private readonly lookupInput = viewChild<Input>('lookupInput');
  private pendingPortion: FoodPortion | null = null;

  readonly allowed = inject(AuthService).hasPrivilege('food_distribute_edit');
  readonly types = signal<FoodType[]>([]);
  readonly servings = signal<FoodServing[]>([]);
  readonly servingsByDay = computed(() => groupServingsByDay(this.servings()));
  readonly servingId = signal<number | null>(null);
  readonly selectedServing = computed(() => this.servings().find(serving => serving.id === this.servingId()));
  readonly lookup = signal('');
  readonly participant = signal<FoodParticipant | null>(null);
  readonly available = computed(() => this.participant()?.orders.filter(order => order.remaining > 0) ?? []);
  readonly selectedDish = signal<number | null>(null);
  readonly dish = computed(() => {
    const orders = this.available();
    return orders.length === 1 ? orders[0].foodTypeId : this.selectedDish();
  });
  readonly busy = signal(false);
  readonly actionError = signal<string | null>(null);
  readonly receipt = signal<Receipt | null>(null);
  readonly undone = signal(false);

  ngOnInit(): void {
    if (!this.allowed) return;
    void this.run(async () => {
      const [types, servings] = await Promise.all([this.api.types(), this.api.servings()]);
      this.types.set(types);
      this.servings.set(servings);
      const current = servings.filter(serving => serving.isCurrent);
      this.servingId.set(current.length === 1 ? current[0].id : null);
    });
  }

  public changeServing(id: number | null): void {
    this.servingId.set(id);
    this.changeLookup('');
  }

  public changeLookup(value: string): void {
    this.lookup.set(value);
    this.participant.set(null);
    this.chooseDish(null);
    this.actionError.set(null);
  }

  public chooseDish(id: number | null): void {
    this.selectedDish.set(id);
    this.pendingPortion = null;
  }

  public search(): void {
    const servingId = this.servingId();
    const number = this.lookup().trim();
    if (!servingId || !number) return;
    this.chooseDish(null);
    void this.run(async () => this.participant.set(await this.api.participant(servingId, number)));
  }

  public handOut(): void {
    const participant = this.participant();
    const servingId = this.servingId();
    const foodTypeId = this.dish();
    if (!participant || !servingId || !foodTypeId || !this.available().some(order => order.foodTypeId === foodTypeId))
      return;

    void this.run(async () => {
      const portion = (this.pendingPortion ??= {
        requestId: crypto.randomUUID(),
        participantId: participant.id,
        foodTypeId,
      });
      try {
        const { id } = await this.api.handOut(servingId, portion);
        this.receipt.set({ id, servingId, foodTypeId, participant });
        this.undone.set(false);
        this.chooseDish(null);
        this.focusLookup();
      } catch (error) {
        if (error instanceof HttpErrorResponse && error.status === 409) {
          this.chooseDish(null);
          await this.refreshParticipant(servingId, participant.id);
        }
        throw error;
      }
      await this.refreshParticipant(servingId, participant.id);
    });
  }

  public undo(): void {
    const receipt = this.receipt();
    if (!receipt) return;
    void this.run(async () => {
      await this.api.undo(receipt.servingId, receipt.id);
      this.receipt.set(null);
      this.undone.set(true);
      if (this.servingId() === receipt.servingId && this.participant()?.id === receipt.participant.id) {
        await this.refreshParticipant(receipt.servingId, receipt.participant.id);
      }
    });
  }

  public dishName(id: number, includeDiet = false): string {
    const food = this.types().find(type => type.id === id);
    return food ? dishLabel(food, this.translation, includeDiet) : String(id);
  }

  public servingDate(date: string): string {
    return formatServingDate(date, this.translation.currentLang());
  }

  private async refreshParticipant(servingId: number, participantId: number): Promise<void> {
    this.participant.set(null);
    this.participant.set(await this.api.participant(servingId, String(participantId)));
  }

  private focusLookup(): void {
    const input = this.lookupInput();
    setTimeout(() => {
      input?.focus();
      input?.select();
    });
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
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
