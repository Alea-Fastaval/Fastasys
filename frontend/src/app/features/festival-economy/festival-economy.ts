import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TableControls, Button, Card, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { NzTableModule } from 'ng-zorro-antd/table';
import { firstValueFrom } from 'rxjs';

interface Owner {
  da: string;
  en: string | null;
}
interface Post {
  scopeId: number;
  name: string;
  owner: Owner | null;
  budgetIncome: number | null;
  budgetExpense: number | null;
  bookedExpense: number | null;
}
interface Baseline {
  scopeId: number;
  id: string;
  title: string;
  post: string;
  kind: 'income' | 'expense';
  quantity: number;
  unitPrice: number;
  owner: Owner | null;
}
interface Year {
  year: number;
  hasApprovedBudget: boolean;
  receiptCount: number;
  manualBankPayments: number | null;
  posts: Post[];
  scenarioLines: Baseline[];
}
interface Overview {
  activeYear: number | null;
  years: Year[];
}
type Panel = 'overview' | 'history';

@Component({
  selector: 'app-festival-economy',
  imports: [TableControls, Select, SelectChoice, FormsModule, Button, Card, TranslatePipe, NzTableModule],
  templateUrl: './festival-economy.html',
  styleUrl: './festival-economy.scss',
})
export class FestivalEconomyComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);
  protected readonly i18nLanguage = this.i18n.currentLang;
  protected readonly panels = ['overview', 'history'] as const;
  protected readonly comparisonFields = ['budgetIncome', 'budgetExpense', 'bookedExpense'] as const;
  protected readonly data = signal<Overview | null>(null);
  protected readonly selectedYear = signal<number | null>(null);
  protected readonly comparisonYear = signal<number | null>(null);
  protected readonly leftPost = signal<number | null>(null);
  protected readonly rightPost = signal<number | null>(null);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly panel = signal<Panel>('overview');
  protected readonly year = computed(() => this.data()?.years.find(row => row.year === this.selectedYear()) ?? null);
  protected readonly otherYear = computed(
    () => this.data()?.years.find(row => row.year === this.comparisonYear()) ?? null,
  );
  protected readonly comparisonYears = computed(
    () =>
      this.data()?.years.filter(
        row =>
          row.year !== this.selectedYear() &&
          (row.hasApprovedBudget || row.receiptCount > 0 || row.manualBankPayments != null),
      ) ?? [],
  );
  protected readonly left = computed(() => this.year()?.posts[this.leftPost() ?? -1] ?? null);
  protected readonly right = computed(() => this.otherYear()?.posts[this.rightPost() ?? -1] ?? null);
  private readonly currency = computed(
    () =>
      new Intl.NumberFormat(this.i18nLanguage() === 'da' ? 'da-DK' : 'en-GB', {
        style: 'currency',
        currency: 'DKK',
      }),
  );

  public ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.failed.set(false);
    try {
      const data = await firstValueFrom(this.http.get<Overview>('/api/economy/overview'));
      this.data.set(data);
      this.changeYear(data.activeYear ?? data.years[0]?.year ?? null);
    } catch {
      this.failed.set(true);
    } finally {
      this.loading.set(false);
    }
  }

  protected changeYear(year: number | null): void {
    this.selectedYear.set(year);
    this.comparisonYear.set(null);
    this.leftPost.set(null);
    this.rightPost.set(null);
  }

  protected owner(owner: Owner | null): string {
    return owner
      ? this.i18nLanguage() === 'en'
        ? owner.en || owner.da
        : owner.da
      : this.i18n.translate('festivalBudget.sharedOwner');
  }

  protected amount(value: number | null | undefined): string {
    return value == null ? '—' : this.currency().format(value);
  }

  protected total(year: Year | null, field: 'budgetIncome' | 'budgetExpense' | 'bookedExpense'): number | null {
    if (!year || (field === 'bookedExpense' ? !year.receiptCount : !year.hasApprovedBudget)) return null;
    return year.posts.reduce((sum, post) => sum + Math.round((post[field] ?? 0) * 100), 0) / 100;
  }

  protected difference(a: number | null, b: number | null): number | null {
    return a === null || b === null ? null : (Math.round(a * 100) - Math.round(b * 100)) / 100;
  }

  protected lineHistory(year: Year, post: Post): Baseline[] {
    return year.scenarioLines.filter(
      line =>
        line.scopeId === post.scopeId && line.post.toLocaleLowerCase('da-DK') === post.name.toLocaleLowerCase('da-DK'),
    );
  }
}
