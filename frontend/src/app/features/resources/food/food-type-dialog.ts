import {
  Button,
  Checkbox,
  Input,
  Select,
  SelectChoice,
  SelectGroup,
  injectDialogClose,
  injectDialogData,
} from '@shared/components';
import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { FoodType } from '@shared/types';
import { FoodApi, FoodServing, FoodTypeFields, foodDiets, foodError } from './food-api';
import { formatServingDate, groupServingsByDay } from './food-labels';

export interface FoodTypeDialogData {
  type: FoodType | null;
  servings: FoodServing[];
  initialServingId?: number;
}

@Component({
  selector: 'app-food-type-dialog',
  imports: [Select, SelectChoice, SelectGroup, Button, Checkbox, Input, DatePipe, FormsModule, TranslatePipe],
  templateUrl: './food-type-dialog.html',
  styles: `
    .dialog-fields {
      display: grid;
      gap: 0.75rem;
    }
  `,
})
export class FoodTypeDialog {
  private readonly api = inject(FoodApi);
  private readonly dialog = injectDialogClose<FoodType>();
  private readonly translation = inject(TranslationService);
  readonly data = injectDialogData<FoodTypeDialogData>();
  readonly diets = foodDiets;
  readonly servingsByDay = groupServingsByDay(this.data.servings);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);

  readonly assignedServings = this.data.servings.filter(
    serving => this.data.type && serving.foodTypeIds.includes(this.data.type.id),
  );
  private readonly initialServing =
    this.data.servings.find(serving => serving.id === this.data.initialServingId) ??
    (this.assignedServings.length === 1 ? this.assignedServings[0] : undefined);

  readonly fields: FoodTypeFields = {
    name: this.data.type?.name ?? '',
    nameEnglish: this.data.type?.nameEnglish ?? '',
    descriptionDanish: this.data.type?.descriptionDanish ?? '',
    descriptionEnglish: this.data.type?.descriptionEnglish ?? '',
    isOfferedInSignup: this.data.type?.isOfferedInSignup ?? true,
    price: this.data.type?.price ?? null,
    mealPeriod: this.initialServing?.mealPeriod ?? this.data.type?.mealPeriod ?? null,
    diet: this.data.type ? this.data.type.diet : 'Standard',
    servingId: this.initialServing?.id ?? null,
  };

  public get selectedServing(): FoodServing | undefined {
    return this.data.servings.find(serving => serving.id === this.fields.servingId);
  }

  public changeServing(id: number): void {
    this.fields.servingId = id;
    this.fields.mealPeriod = this.selectedServing?.mealPeriod ?? null;
  }

  public servingDate(date: string): string {
    return formatServingDate(date, this.translation.currentLang());
  }

  public cancel(): void {
    if (!this.saving()) this.dialog();
  }

  public async save(): Promise<void> {
    if (this.saving() || !this.selectedServing) return;
    this.error.set(null);
    this.saving.set(true);

    try {
      this.dialog(await this.api.saveType(this.fields, this.data.type?.id ?? null));
    } catch (error) {
      this.error.set(foodError(error));
      this.saving.set(false);
    }
  }
}
