import { Input } from '../../shared/components/input/input';
import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { NzTableModule } from 'ng-zorro-antd/table';
import { TableControls, Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';

interface OutstandingRow {
  id: number;
  name: string;
  signupPrice: number;
  amountPaid: number;
  difference: number;
}
interface OutstandingReport {
  rows: OutstandingRow[];
  totalDifference: number;
}

@Component({
  selector: 'app-outstanding-payments',
  imports: [TableControls, Input, FormsModule, RouterLink, NzTableModule, Button, Card, TranslatePipe],
  templateUrl: './outstanding-payments.html',
  styleUrl: './outstanding-payments.scss',
})
export class OutstandingPaymentsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);
  protected readonly mayViewParticipant = inject(AuthService).hasPrivilege('participant_view', 'participant_edit');
  protected readonly report = signal<OutstandingReport | null>(null);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly query = signal('');
  protected readonly rows = computed(() => {
    const input = this.query().trim().toLocaleLowerCase(this.i18n.currentLang());
    return (this.report()?.rows ?? []).filter(
      row =>
        !input || String(row.id).includes(input) || row.name.toLocaleLowerCase(this.i18n.currentLang()).includes(input),
    );
  });
  private readonly formatter = computed(
    () =>
      new Intl.NumberFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        style: 'currency',
        currency: 'DKK',
      }),
  );

  public ngOnInit(): void {
    this.load();
  }

  protected money(value: number): string {
    return this.formatter().format(value);
  }

  protected load(): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.failed.set(false);
    this.http.get<OutstandingReport>('/api/accounting-overview/outstanding').subscribe({
      next: report => {
        this.report.set(report);
        this.loading.set(false);
      },
      error: () => {
        this.report.set(null);
        this.loading.set(false);
        this.failed.set(true);
      },
    });
  }
}
