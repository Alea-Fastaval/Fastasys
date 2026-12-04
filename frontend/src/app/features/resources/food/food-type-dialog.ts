import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { FoodType } from '@shared/types';
import { FoodApi, FoodServing, FoodTypeFields, foodDiets, foodError } from './food-api';
import { formatServingDate, groupServingsByDay } from './food-labels';

export interface FoodTypeDialogData {
  type: FoodType | null;
  servings: FoodServing[];
}

@Component({
  selector: 'app-food-type-dialog',
  imports: [
    DatePipe,
    FormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    TranslatePipe,
  ],
  templateUrl: './food-type-dialog.html',
  styles: `
    mat-dialog-content {
      display: grid;
      gap: 0.75rem;
    }
  `,
})
export class FoodTypeDialog {
  private readonly api = inject(FoodApi);
  private readonly dialog = inject(MatDialogRef<FoodTypeDialog, FoodType>);
  private readonly translation = inject(TranslationService);
  readonly data = inject<FoodTypeDialogData>(MAT_DIALOG_DATA);
  readonly diets = foodDiets;
  readonly servingsByDay = groupServingsByDay(this.data.servings);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);

  readonly assignedServings = this.data.servings.filter(
    serving => this.data.type && serving.foodTypeIds.includes(this.data.type.id),
  );
  readonly fields: FoodTypeFields = {
    name: this.data.type?.name ?? '',
    nameEnglish: this.data.type?.nameEnglish ?? '',
    price: this.data.type?.price ?? null,
    mealPeriod: this.data.type?.mealPeriod ?? null,
    diet: this.data.type ? this.data.type.diet : 'Standard',
    servingId: this.assignedServings.length === 1 ? this.assignedServings[0].id : null,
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

  public async save(): Promise<void> {
    if (this.saving() || !this.selectedServing) return;
    this.error.set(null);
    this.saving.set(true);
    this.dialog.disableClose = true;
    try {
      this.dialog.close(await this.api.saveType(this.fields, this.data.type?.id ?? null));
    } catch (error) {
      this.error.set(foodError(error));
      this.saving.set(false);
      this.dialog.disableClose = false;
    }
  }
}
