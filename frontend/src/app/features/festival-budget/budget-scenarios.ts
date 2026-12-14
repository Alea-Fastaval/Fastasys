import { NgTemplateOutlet } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Button, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { firstValueFrom } from 'rxjs';

interface BudgetLine {
  scopeId: number;
  id: string;
  post: string;
  title: string;
  kind: 'income' | 'expense';
  quantity: number;
  unitPrice: number;
  owner: { da: string; en: string | null } | null;
}

interface Baseline {
  activeYear: number | null;
  baselineYear: number | null;
  hasBaseline: boolean;
  approvedActiveNet: number | null;
  lines: BudgetLine[];
}

interface EditableAmounts {
  quantity: number | null;
  price: number | null;
  discount: number | null;
}

interface Alternative {
  id: number;
  changes: Record<string, EditableAmounts>;
}

export function lineNet(kind: BudgetLine['kind'], inputs: EditableAmounts): number | null {
  const { price, quantity, discount } = inputs;
  if (
    price === null ||
    quantity === null ||
    discount === null ||
    !Number.isInteger(quantity) ||
    quantity < 0 ||
    quantity > 100000 ||
    !Number.isFinite(price) ||
    price < 0 ||
    price > 10000000 ||
    !Number.isFinite(discount) ||
    discount < 0 ||
    (kind === 'expense' && discount !== 0) ||
    Math.round(price * 100) / 100 !== price ||
    Math.round(discount * 100) / 100 !== discount
  )
    return null;
  const gross = quantity * Math.round(price * 100);
  if (gross > 1e11 || Math.round(discount * 100) > gross) return null;
  return kind === 'income' ? gross - Math.round(discount * 100) : -gross;
}

@Component({
  selector: 'app-budget-scenarios',
  imports: [Button, FormsModule, Input, NgTemplateOutlet, TranslatePipe],
  templateUrl: './budget-scenarios.html',
  styleUrl: './budget-scenarios.scss',
})
export class BudgetScenariosComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);
  protected readonly data = signal<Baseline | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal(false);
  protected readonly filter = signal('');
  protected readonly alternatives = signal<Alternative[]>([{ id: 1, changes: {} }]);
  private sequence = 1;

  protected readonly displayLines = computed(() => {
    const term = this.filter().trim().toLocaleLowerCase();
    return (this.data()?.lines ?? []).filter(line =>
      [line.post, line.title, this.owner(line)].some(value => value.toLocaleLowerCase().includes(term)),
    );
  });
  private readonly currency = computed(
    () =>
      new Intl.NumberFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        style: 'currency',
        currency: 'DKK',
      }),
  );
  protected readonly baselineNet = computed(() => this.total());
  protected readonly totals = computed(() => new Map(this.alternatives().map(item => [item.id, this.total(item)])));

  public ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.busy.set(true);
    this.error.set(false);
    try {
      this.data.set(await firstValueFrom(this.http.get<Baseline>('/api/economy/overview/scenario-baseline')));
    } catch {
      this.error.set(true);
    } finally {
      this.busy.set(false);
    }
  }

  protected price(value: number | null | undefined): string {
    return value == null ? '—' : this.currency().format(value);
  }

  protected delta(id: number): number | null {
    const baseline = this.baselineNet();
    const total = this.totals().get(id);
    return baseline == null || total == null ? null : (Math.round(total * 100) - Math.round(baseline * 100)) / 100;
  }

  protected owner(line: BudgetLine): string {
    return line.owner
      ? this.i18n.currentLang() === 'en'
        ? line.owner.en || line.owner.da
        : line.owner.da
      : this.i18n.translate('festivalBudget.sharedOwner');
  }

  protected key(line: BudgetLine): string {
    return line.scopeId + '/' + line.id;
  }
  protected name(id: number): string {
    return this.i18n.translate('budgetScenarios.alternative') + ' ' + id;
  }

  protected add(): void {
    if (this.alternatives().length < 6)
      this.alternatives.update(items => [...items, { id: ++this.sequence, changes: {} }]);
  }
  protected remove(id: number): void {
    if (this.alternatives().length > 1) this.alternatives.update(items => items.filter(item => item.id !== id));
  }

  protected values(line: BudgetLine, alternative?: Alternative): EditableAmounts {
    return alternative?.changes[this.key(line)] ?? { quantity: line.quantity, price: line.unitPrice, discount: 0 };
  }

  protected amount(line: BudgetLine, alternative?: Alternative): number | null {
    const cents = lineNet(line.kind, this.values(line, alternative));
    return cents === null ? null : Math.abs(cents) / 100;
  }

  protected set(line: BudgetLine, id: number, field: keyof EditableAmounts, value: number | null): void {
    this.alternatives.update(items =>
      items.map(item =>
        item.id === id
          ? { ...item, changes: { ...item.changes, [this.key(line)]: { ...this.values(line, item), [field]: value } } }
          : item,
      ),
    );
  }

  private total(alternative?: Alternative): number | null {
    let cents = 0;
    for (const line of this.data()?.lines ?? []) {
      const row = lineNet(line.kind, this.values(line, alternative));
      if (row === null) return null;
      cents += row;
    }
    return Number.isSafeInteger(cents) ? cents / 100 : null;
  }
}
