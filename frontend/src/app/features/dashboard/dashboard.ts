import { NgTemplateOutlet } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Card, Button } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { DashboardLiveService } from '../../shared/services/dashboard-live.service';
import { auditTime, filter, finalize, fromEvent, interval, merge, tap } from 'rxjs';

import { DashboardDataService, type DashboardData, type OrderCount } from './dashboard-data.service';
export type { DashboardData } from './dashboard-data.service';

function chartBars(rows: { label: string; count: number }[]) {
  const maximum = rows.reduce((max, row) => Math.max(max, row.count), 1);
  return rows.map(row => ({ ...row, width: (row.count / maximum) * 100 }));
}

@Component({
  selector: 'app-dashboard',
  imports: [Button, Card, NgTemplateOutlet, TranslatePipe],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.scss',
})
export class DashboardComponent implements OnInit {
  private readonly dashboardData = inject(DashboardDataService);
  private readonly live = inject(DashboardLiveService);
  private fetching = false;
  private pending = false;
  private readonly destroyRef = inject(DestroyRef);
  private readonly translation = inject(TranslationService);
  private readonly locale = computed(() => (this.translation.currentLang() === 'da' ? 'da-DK' : 'en-GB'));
  private readonly dateFormat = computed(
    () => new Intl.DateTimeFormat(this.locale(), { dateStyle: 'medium', timeZone: 'UTC' }),
  );

  readonly loading = signal(true);
  readonly liveConnected = signal(false);
  readonly stale = signal(false);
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
    merge(
      this.live.events.pipe(
        tap(event => {
          if (event === 'unavailable') this.liveConnected.set(false);
          if (event === 'connected') this.liveConnected.set(true);
        }),
        filter(event => event !== 'unavailable'),
      ),
      fromEvent(window, 'focus'),
      // Rolling 24/72-hour and 7-day windows can change without a database write; this also provides
      // a low-frequency recovery snapshot when the transport is unavailable (not the live mechanism).
      interval(60000),
    )
      .pipe(auditTime(200), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());
    this.load();
  }

  public load(): void {
    if (this.fetching) {
      this.pending = true;
      return;
    }
    if (!this.data()) this.loading.set(true);
    this.fetching = true;
    this.dashboardData
      .read()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => {
          this.fetching = false;
          if (this.pending && !this.destroyRef.destroyed) {
            this.pending = false;
            this.load();
          }
        }),
      )
      .subscribe({
        next: data => {
          this.data.set(data);
          this.loading.set(false);
          this.stale.set(false);
        },
        error: () => {
          this.loading.set(false);
          this.stale.set(true);
        },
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
