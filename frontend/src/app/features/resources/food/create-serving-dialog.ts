import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DATE_LOCALE, provideNativeDateAdapter } from '@angular/material/core';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { MealPeriod } from '@shared/types';
import { FoodApi, FoodServing, foodError, mealPeriods } from './food-api';
import { formatServingDate } from './food-labels';

function twoDigits(value: number): string {
  return String(value).padStart(2, '0');
}

function clockTime(value: Date): string {
  return twoDigits(value.getHours()) + ':' + twoDigits(value.getMinutes());
}

@Component({
  selector: 'app-create-serving-dialog',
  imports: [
    FormsModule,
    MatButtonModule,
    MatDatepickerModule,
    MatTimepickerModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    TranslatePipe,
  ],
  providers: [
    provideNativeDateAdapter(),
    {
      provide: MAT_DATE_LOCALE,
      useFactory: () => (inject(TranslationService).currentLang() === 'da' ? 'da-DK' : 'en-GB'),
    },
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
  readonly serving = inject<FoodServing | null>(MAT_DIALOG_DATA, { optional: true });
  readonly servingDay = this.serving
    ? formatServingDate(this.serving.date, inject(TranslationService).currentLang())
    : '';
  date: Date | null = this.serving ? new Date(this.serving.date + 'T00:00') : null;
  mealPeriod: MealPeriod = this.serving?.mealPeriod ?? 'Breakfast';
  startsAt: Date | null = this.serving ? new Date(this.serving.date + 'T' + this.serving.startsAt) : null;
  endsAt: Date | null = this.serving ? new Date(this.serving.date + 'T' + this.serving.endsAt) : null;
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);

  public async save(): Promise<void> {
    if (this.saving() || !this.date || !this.startsAt || !this.endsAt) return;
    this.error.set(null);
    this.saving.set(true);
    this.dialog.disableClose = true;
    try {
      const date = [this.date.getFullYear(), twoDigits(this.date.getMonth() + 1), twoDigits(this.date.getDate())].join(
        '-',
      );
      const startsAt = clockTime(this.startsAt);
      const endsAt = clockTime(this.endsAt);
      this.dialog.close(
        this.serving
          ? await this.api.updateServing(this.serving.id, startsAt, endsAt)
          : await this.api.createServing({ date, mealPeriod: this.mealPeriod, startsAt, endsAt }),
      );
    } catch (error) {
      this.saving.set(false);
      this.dialog.disableClose = false;
      this.error.set(foodError(error));
    }
  }
}
