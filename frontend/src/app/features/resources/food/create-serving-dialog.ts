import { DatePickerControls, TimePickerControls, Button, Select, SelectChoice } from '@shared/components';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NativeDateAdapter, NzDateAdapter } from 'ng-zorro-antd/core/time';
import { da_DK, en_GB, NZ_DATE_CONFIG, NZ_DATE_LOCALE, NZ_I18N, NzI18nService } from 'ng-zorro-antd/i18n';
import { NzDatePickerModule } from 'ng-zorro-antd/date-picker';
import { NzTimePickerModule } from 'ng-zorro-antd/time-picker';
import { NZ_MODAL_DATA, NzModalRef } from 'ng-zorro-antd/modal';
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
    DatePickerControls,
    TimePickerControls,
    Select,
    SelectChoice,
    Button,
    FormsModule,
    NzDatePickerModule,
    NzTimePickerModule,
    TranslatePipe,
  ],
  providers: [
    NzI18nService,
    { provide: NzDateAdapter, useClass: NativeDateAdapter },
    { provide: NZ_DATE_CONFIG, useValue: { firstDayOfWeek: 1 } },
    {
      provide: NZ_DATE_LOCALE,
      useFactory: () => (inject(TranslationService).currentLang() === 'da' ? 'da-DK' : 'en-GB'),
    },
    {
      provide: NZ_I18N,
      useFactory: () => (inject(TranslationService).currentLang() === 'da' ? da_DK : en_GB),
    },
  ],
  templateUrl: './create-serving-dialog.html',
  styles: `
    .dialog-fields {
      display: grid;
      gap: 0.5rem;
    }

    .form-field > label {
      justify-self: start;
    }
  `,
})
export class CreateServingDialog {
  private readonly api = inject(FoodApi);
  private readonly dialog = inject(NzModalRef<CreateServingDialog, FoodServing>);
  readonly periods = mealPeriods;
  readonly serving = inject<FoodServing | null>(NZ_MODAL_DATA);
  readonly servingDay = this.serving
    ? formatServingDate(this.serving.date, inject(TranslationService).currentLang())
    : '';
  date: Date | null = this.serving ? new Date(this.serving.date + 'T00:00') : null;
  mealPeriod: MealPeriod = this.serving?.mealPeriod ?? 'Breakfast';
  startsAt: Date | null = this.serving ? new Date(this.serving.date + 'T' + this.serving.startsAt) : null;
  endsAt: Date | null = this.serving ? new Date(this.serving.date + 'T' + this.serving.endsAt) : null;
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);

  public cancel(): void {
    if (!this.saving()) this.dialog.close();
  }

  public async save(): Promise<void> {
    if (this.saving() || !this.date || !this.startsAt || !this.endsAt) return;
    this.error.set(null);
    this.saving.set(true);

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

      this.error.set(foodError(error));
    }
  }
}
