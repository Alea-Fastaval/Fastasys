import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Button, Card, Input } from '@shared/components';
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
type DiscountKind = 'none' | 'alea' | 'organizer' | 'youth';
interface ScenarioLine {
  key: number;
  sourceId: string;
  title: string;
  kind: 'income' | 'expense';
  baseQuantity: number;
  basePrice: number;
  quantity: number | null;
  price: number | null;
  discountKind: DiscountKind;
  discount: number | null;
  discountedQuantity: number | null;
}
type Panel = 'overview' | 'history' | 'scenario';

export function scenarioBaseYear(activeYear: number | null): number | null {
  return activeYear === null ? null : activeYear - 1;
}

export function calculateScenario(
  lines: readonly Pick<
    ScenarioLine,
    'kind' | 'quantity' | 'price' | 'discountKind' | 'discount' | 'discountedQuantity'
  >[],
): number | null {
  let total = 0;
  for (const row of lines) {
    const quantity = row.quantity;
    const price = row.price;
    const discount = row.discountKind === 'none' ? 0 : row.discount;
    const count = row.discountKind === 'none' ? 0 : row.discountedQuantity;
    if (
      quantity === null ||
      price === null ||
      discount === null ||
      count === null ||
      !Number.isInteger(quantity) ||
      quantity < 0 ||
      quantity > 100000 ||
      !Number.isInteger(count) ||
      count < 0 ||
      count > quantity ||
      !Number.isFinite(price) ||
      price < 0 ||
      price > 10000000 ||
      !Number.isFinite(discount) ||
      discount < 0 ||
      discount > price ||
      Math.round(price * 100) / 100 !== price ||
      Math.round(discount * 100) / 100 !== discount ||
      (row.kind === 'expense' && (discount || count))
    )
      return null;
    const cents = quantity * Math.round(price * 100) - count * Math.round(discount * 100);
    if (cents > 1e11) return null;
    total += row.kind === 'income' ? cents : -cents;
  }
  return total / 100;
}

@Component({
  selector: 'app-festival-economy',
  imports: [FormsModule, Button, Card, Input, TranslatePipe, NzTableModule],
  templateUrl: './festival-economy.html',
  styleUrl: './festival-economy.scss',
})
export class FestivalEconomyComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);
  protected readonly i18nLanguage = this.i18n.currentLang;
  protected readonly panels = ['overview', 'history', 'scenario'] as const;
  protected readonly comparisonFields = ['budgetIncome', 'budgetExpense', 'bookedExpense'] as const;
  protected readonly data = signal<Overview | null>(null);
  protected readonly selectedYear = signal<number | null>(null);
  protected readonly comparisonYear = signal<number | null>(null);
  protected readonly leftPost = signal<number | null>(null);
  protected readonly rightPost = signal<number | null>(null);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly panel = signal<Panel>('overview');
  protected readonly selectedBaseline = signal<number | null>(null);
  protected readonly rows = signal<ScenarioLine[]>([]);
  protected readonly sum = computed(() => calculateScenario(this.rows()));
  protected readonly baselineSum = computed(
    () =>
      this.rows().reduce(
        (total, row) => total + (row.kind === 'income' ? 1 : -1) * row.baseQuantity * Math.round(row.basePrice * 100),
        0,
      ) / 100,
  );
  private sequence = 0;
  protected readonly year = computed(() => this.data()?.years.find(row => row.year === this.selectedYear()) ?? null);
  protected readonly scenarioYear = computed(() => scenarioBaseYear(this.data()?.activeYear ?? null));
  protected readonly scenarioBaseline = computed(
    () => this.data()?.years.find(row => row.year === this.scenarioYear() && row.hasApprovedBudget) ?? null,
  );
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
      if (this.data()?.activeYear !== data.activeYear) {
        this.rows.set([]);
        this.selectedBaseline.set(null);
      }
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

  protected addScenario(): void {
    const source = this.scenarioBaseline()?.scenarioLines[this.selectedBaseline() ?? -1];
    if (!source || this.alreadyIncluded(source) || this.rows().length >= 100) return;
    this.rows.update(rows => [
      ...rows,
      {
        key: ++this.sequence,
        sourceId: source.scopeId + '/' + source.id,
        title: source.post + ' · ' + source.title,
        kind: source.kind,
        baseQuantity: source.quantity,
        basePrice: source.unitPrice,
        quantity: source.quantity,
        price: source.unitPrice,
        discountKind: 'none',
        discount: 0,
        discountedQuantity: 0,
      },
    ]);
  }

  protected alreadyIncluded(line: Baseline): boolean {
    return this.rows().some(row => row.sourceId === line.scopeId + '/' + line.id);
  }

  protected lineHistory(year: Year, post: Post): Baseline[] {
    return year.scenarioLines.filter(
      line =>
        line.scopeId === post.scopeId && line.post.toLocaleLowerCase('da-DK') === post.name.toLocaleLowerCase('da-DK'),
    );
  }

  protected update<K extends keyof ScenarioLine>(key: number, field: K, value: ScenarioLine[K]): void {
    this.rows.update(rows => rows.map(row => (row.key === key ? { ...row, [field]: value } : row)));
  }

  protected remove(key: number): void {
    this.rows.update(rows => rows.filter(row => row.key !== key));
  }
}
