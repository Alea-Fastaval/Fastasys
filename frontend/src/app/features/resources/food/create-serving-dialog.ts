import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { TranslatePipe } from '@shared/pipes';
import { FoodApi, FoodServing, ServingFields, foodError, mealPeriods } from './food-api';

@Component({
  selector: 'app-create-serving-dialog',
  imports: [
    FormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    TranslatePipe,
  ],
  templateUrl: './create-serving-dialog.html',
  styles: `
    mat-dialog-content {
      display: grid;
      gap: 0.5rem;
    }
  `,
})
export class CreateServingDialog {
  private readonly api = inject(FoodApi);
  private readonly dialog = inject(MatDialogRef<CreateServingDialog, FoodServing>);
  readonly periods = mealPeriods;
  readonly fields: ServingFields = { date: '', mealPeriod: 'Breakfast', startsAt: '', endsAt: '' };
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);

  public async save(): Promise<void> {
    if (this.saving()) return;
    this.error.set(null);
    this.saving.set(true);
    this.dialog.disableClose = true;
    try {
      this.dialog.close(await this.api.createServing(this.fields));
    } catch (error) {
      this.saving.set(false);
      this.dialog.disableClose = false;
      this.error.set(foodError(error));
    }
  }
}
