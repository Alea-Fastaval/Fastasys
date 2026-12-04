import { NgTemplateOutlet } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';

interface OrderCount {
  id: number;
  name: string;
  nameEnglish: string | null;
  size: string | null;
  ordered: number;
  handedOut?: number | null;
}

export interface DashboardData {
  registrations: {
    total: number;
    last24Hours: number;
    last7Days: number;
    byDay: { date: string; count: number }[];
    byCategory: { id: number; name: string; count: number }[];
    ageReferenceDate: string;
    ageBands: number[];
    unknownAge: number;
    averageAge: number | null;
  };
  checkIns: { total: number; last24Hours: number; last72Hours: number; noShows: number };
  wear: OrderCount[];
  food: OrderCount[];
}

function chartBars(rows: { label: string; count: number }[]) {
  const maximum = rows.reduce((max, row) => Math.max(max, row.count), 1);
  return rows.map(row => ({ ...row, width: (row.count / maximum) * 100 }));
}

@Component({
  selector: 'app-dashboard',
  imports: [Card, MatButtonModule, NgTemplateOutlet, TranslatePipe],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.scss',
})
export class DashboardComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly translation = inject(TranslationService);
  private readonly locale = computed(() => (this.translation.currentLang() === 'da' ? 'da-DK' : 'en-GB'));
  private readonly dateFormat = computed(
    () => new Intl.DateTimeFormat(this.locale(), { dateStyle: 'medium', timeZone: 'UTC' }),
  );

  readonly loading = signal(true);
  readonly data = signal<DashboardData | null>(null);
  readonly ageBandLabels = ['0–9', '10–19', '20–29', '30–39', '40–49', '50+'];
  readonly dailyChart = computed(() =>
    chartBars(
      (this.data()?.registrations.byDay ?? []).map(day => ({ label: this.formatDate(day.date), count: day.count })),
    ),
  );
  readonly categoryChart = computed(() =>
    chartBars((this.data()?.registrations.byCategory ?? []).map(row => ({ label: row.name, count: row.count }))),
  );
  readonly foodChart = computed(() =>
    chartBars((this.data()?.food ?? []).map(row => ({ label: this.orderName(row), count: row.ordered }))),
  );

  public ngOnInit(): void {
    this.load();
  }

  public load(): void {
    this.loading.set(true);
    this.http
      .get<DashboardData>('/api/dashboard')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: data => {
          this.data.set(data);
          this.loading.set(false);
        },
        error: () => this.loading.set(false),
      });
  }

  public formatDate(date: string): string {
    return this.dateFormat().format(new Date(date));
  }

  public formatAge(age: number): string {
    return new Intl.NumberFormat(this.locale(), { maximumFractionDigits: 1 }).format(age);
  }

  public orderName(row: OrderCount): string {
    const name = this.translation.currentLang() === 'en' && row.nameEnglish ? row.nameEnglish : row.name;
    return row.size ? `${name} (${row.size})` : name;
  }
}
