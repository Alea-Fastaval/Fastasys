import { NgTemplateOutlet } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { Card, Button } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { readAccessPreview } from '../../shared/services/preview-storage';
import { DashboardLiveService, DashboardLiveStatus } from '../../shared/services/dashboard-live.service';
import { auditTime, filter, finalize, fromEvent, interval, merge, tap, timeout, type Subscription } from 'rxjs';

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
  private readonly liveStatus = inject(DashboardLiveStatus);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly identity = computed(() => {
    const user = this.auth.currentUser();
    const preview = this.auth.accessPreview();
    return this.auth.isAuthenticated()
      ? `${user?.id ?? ''}:${this.auth.getToken()}:${preview?.ticket ?? readAccessPreview()?.ticket ?? ''}`
      : null;
  });
  private activeRequest?: Subscription;
  private fetching = false;
  private pending = false;
  private readonly destroyRef = inject(DestroyRef);
  private initialized = false;
  private requestIdentity: string | null = null;
  private readonly translation = inject(TranslationService);
  private readonly locale = computed(() => (this.translation.currentLang() === 'da' ? 'da-DK' : 'en-GB'));
  private readonly dateFormat = computed(
    () => new Intl.DateTimeFormat(this.locale(), { dateStyle: 'medium', timeZone: 'UTC' }),
  );

  readonly loading = signal(true);
  readonly liveConnected = this.liveStatus.connected.asReadonly();
  readonly stale = this.liveStatus.stale.asReadonly();
  readonly connectionLost = computed(() => this.liveStatus.hasConnected() && !this.liveConnected());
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

  constructor() {
    effect(() => {
      const identity = this.identity();
      if (!this.initialized || identity === this.requestIdentity) return;
      untracked(() => {
        this.requestIdentity = identity;
        this.pending = false;
        this.activeRequest?.unsubscribe();
        this.data.set(null);
        if (identity === null) {
          this.liveStatus.deactivate();
          this.loading.set(false);
          this.redirectExpiredDashboard();
        } else {
          this.liveStatus.activate();
          this.loading.set(true);
          this.load();
        }
      });
    });
  }

  public ngOnInit(): void {
    this.requestIdentity = this.identity();
    this.initialized = true;
    if (this.requestIdentity === null) {
      this.loading.set(false);
      this.redirectExpiredDashboard();
      return;
    }
    this.liveStatus.activate();
    this.destroyRef.onDestroy(() => this.liveStatus.deactivate());
    merge(
      this.live.events.pipe(
        tap(event => {
          if (event === 'unavailable') this.liveStatus.connectionChanged(false);
          if (event === 'connected') this.liveStatus.connectionChanged(true);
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
    // Also detect expiry when HTTP-only preview or an unavailable live transport has no socket event.
    if (!this.auth.isAuthenticated() || !this.auth.hasUnexpiredToken()) return;
    const identity = this.identity();
    if (identity === null) return;
    if (this.fetching) {
      this.pending = true;
      return;
    }
    if (!this.data()) this.loading.set(true);
    this.fetching = true;
    const snapshotEpoch = this.liveStatus.snapshotEpoch();
    this.activeRequest = this.dashboardData
      .read()
      .pipe(
        timeout(20000),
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
          if (identity !== this.identity()) return;
          this.data.set(data);
          this.loading.set(false);
          this.liveStatus.snapshotReceived(snapshotEpoch);
          this.liveStatus.stale.set(false);
        },
        error: () => {
          if (identity !== this.identity()) return;
          this.loading.set(false);
          this.liveStatus.stale.set(true);
        },
      });
  }

  private redirectExpiredDashboard(): void {
    // The transport's ordinary JWT-expiry check may have logged out without an HTTP 401.
    // Do not override an existing logout/guard redirect, another destination, or a new login.
    queueMicrotask(() => {
      if (this.destroyRef.destroyed || this.auth.isAuthenticated()) return;
      const navigation = this.router.currentNavigation();
      const destination = navigation?.finalUrl ?? navigation?.extractedUrl ?? this.router.parseUrl(this.router.url);
      if (this.router.serializeUrl(destination).split(/[?#]/, 1)[0] !== '/') return;
      void this.router.navigate(['/login'], { replaceUrl: true });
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
