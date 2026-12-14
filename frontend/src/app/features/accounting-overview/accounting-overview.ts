import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { NzTableModule } from 'ng-zorro-antd/table';
import { TableControls, Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';

export const ACCOUNTING_PRIVILEGES = ['accounting_view', 'accounting_edit'] as const;
export const accountingViewGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(...ACCOUNTING_PRIVILEGES) || inject(Router).createUrlTree(['/']);

interface AccountingLine {
  category: string;
  name: string;
  nameEnglish: string | null;
  quantity: number;
  amount: number;
}
interface AccountingReport {
  charges: AccountingLine[];
  chargeTotal: number;
  recordedParticipantPayments: number;
  sales: AccountingLine[];
  recordedSalesTotal: number;
}
interface AccountingGroup {
  category: string;
  rows: AccountingLine[];
  sum: number;
}

export function groupAccountingLines(lines: AccountingLine[]): AccountingGroup[] {
  const groups = new Map<string, AccountingGroup>();
  for (const row of lines) {
    const group = groups.get(row.category) ?? { category: row.category, rows: [], sum: 0 };
    group.rows.push(row);
    group.sum += Math.round(row.amount * 100);
    groups.set(row.category, group);
  }
  return [...groups.values()].map(group => ({ ...group, sum: group.sum / 100 }));
}

@Component({
  selector: 'app-accounting-overview',
  imports: [TableControls, NzTableModule, Button, Card, TranslatePipe],
  templateUrl: './accounting-overview.html',
  styleUrl: './accounting-overview.scss',
})
export class AccountingOverviewComponent implements OnInit {
  private readonly http = inject(HttpClient);
  protected readonly i18n = inject(TranslationService);
  protected readonly report = signal<AccountingReport | null>(null);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly charges = computed(() => groupAccountingLines(this.report()?.charges ?? []));
  protected readonly sales = computed(() => groupAccountingLines(this.report()?.sales ?? []));
  private readonly currency = computed(
    () =>
      new Intl.NumberFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        style: 'currency',
        currency: 'DKK',
      }),
  );

  public ngOnInit(): void {
    this.load();
  }

  protected amount(value: number): string {
    return this.currency().format(value);
  }

  protected load(): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.failed.set(false);
    this.http.get<AccountingReport>('/api/accounting-overview').subscribe({
      next: report => {
        this.report.set(report);
        this.loading.set(false);
      },
      error: () => {
        this.loading.set(false);
        this.failed.set(true);
      },
    });
  }
}
