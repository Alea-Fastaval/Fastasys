import { Checkbox } from '../../shared/components/checkbox/checkbox';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router } from '@angular/router';
import {
  DrawerControls,
  ModalControls,
  TableControls,
  Badge,
  Button,
  Card,
  Input,
  Select,
  SelectChoice,
} from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { FestivalYearService } from '@shared/services/festival-year.service';
import { NzDrawerModule } from 'ng-zorro-antd/drawer';
import { NzModalModule } from 'ng-zorro-antd/modal';
import { NzTableModule } from 'ng-zorro-antd/table';
import { firstValueFrom } from 'rxjs';

export const RECEIPT_MANAGE = 'finance_receipt_manage';
export const receiptGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(RECEIPT_MANAGE) || inject(Router).createUrlTree(['/']);

interface Target {
  scopeId: number;
  budgetLineId: string;
  post: string;
  title: string;
  owner: string | null;
}
interface Allocation {
  key: string;
  amount: number;
}
interface Receipt {
  id: number;
  reference: string;
  stamp: string;
  date: string;
  description: string;
  purchaser: string;
  note: string | null;
  amount: number;
  isPersonalExpense: boolean;
  postedAtUtc: string | null;
  voidedAtUtc: string | null;
  voidReason: string | null;
  reimbursedOn: string | null;
  attachment: string | null;
  allocations: { scopeId: number; budgetLineId: string; post: string; lineTitle: string; amount: number }[];
}
interface Editor {
  row: Receipt | null;
  date: string;
  description: string;
  purchaser: string;
  note: string | null;
  amount: number;
  isPersonalExpense: boolean;
  allocations: Allocation[];
}
type Action = 'post' | 'void' | 'reimburse';

@Component({
  selector: 'app-festival-receipts',
  imports: [
    DrawerControls,
    ModalControls,
    TableControls,
    Checkbox,
    Select,
    SelectChoice,
    FormsModule,
    Badge,
    Button,
    Card,
    Input,
    TranslatePipe,
    NzDrawerModule,
    NzModalModule,
    NzTableModule,
  ],
  templateUrl: './festival-receipts.html',
  styleUrl: './festival-receipts.scss',
})
export class FestivalReceiptsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly festival = inject(FestivalYearService);
  private readonly i18n = inject(TranslationService);
  private readonly year = signal<number | null>(null);
  protected readonly rows = signal<Receipt[]>([]);
  protected readonly choices = signal<Target[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly booked = computed(() => this.sum(this.rows().filter(row => row.postedAtUtc && !row.voidedAtUtc)));
  protected readonly owed = computed(() =>
    this.sum(
      this.rows().filter(row => row.isPersonalExpense && row.postedAtUtc && !row.voidedAtUtc && !row.reimbursedOn),
    ),
  );
  private readonly currency = computed(
    () =>
      new Intl.NumberFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        style: 'currency',
        currency: 'DKK',
      }),
  );
  protected editor: Editor | null = null;
  protected selectedFile: File | null = null;
  protected decision: { row: Receipt; action: Action } | null = null;
  protected reason = '';
  protected paymentDate = '';

  public ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    await this.perform(async () => {
      const year = await this.festival.refresh();
      if (!year) {
        this.error.set('festivalBudget.noYear');
        return;
      }
      this.year.set(year);
      const [rows, choices] = await Promise.all([
        firstValueFrom(this.http.get<Receipt[]>(this.url())),
        firstValueFrom(this.http.get<Target[]>(this.url('/budget-lines'))),
      ]);
      this.rows.set(rows);
      this.choices.set(choices);
    });
  }

  protected open(row?: Receipt): void {
    this.error.set('');
    this.selectedFile = null;
    this.editor = {
      row: row ?? null,
      date: row?.date ?? '',
      description: row?.description ?? '',
      purchaser: row?.purchaser ?? '',
      note: row?.note ?? null,
      amount: row?.amount ?? 0,
      isPersonalExpense: row?.isPersonalExpense ?? false,
      allocations: row?.allocations.map(item => ({ key: this.targetKey(item), amount: item.amount })) ?? [],
    };
  }

  protected close(): void {
    if (this.busy()) return;
    this.editor = null;
    this.selectedFile = null;
    this.error.set('');
  }

  protected async save(): Promise<void> {
    const editor = this.editor;
    if (!editor) return;
    await this.perform(async () => {
      const body = {
        stamp: editor.row?.stamp ?? null,
        date: editor.date,
        description: editor.description,
        purchaser: editor.purchaser,
        note: editor.note,
        amount: editor.amount,
        isPersonalExpense: editor.isPersonalExpense,
        allocations: editor.allocations.map(item => {
          const [scopeId, budgetLineId] = item.key.split(':');
          return { scopeId: Number(scopeId), budgetLineId, amount: item.amount };
        }),
      };
      editor.row = await firstValueFrom(
        editor.row
          ? this.http.put<Receipt>(this.url('/' + editor.row.id), body)
          : this.http.post<Receipt>(this.url(), body),
      );
      this.accept(editor.row);
      if (this.selectedFile) {
        const form = new FormData();
        form.set('stamp', editor.row.stamp);
        form.set('file', this.selectedFile);
        editor.row = await firstValueFrom(this.http.post<Receipt>(this.url('/' + editor.row.id + '/attachment'), form));
        this.accept(editor.row);
      }
      this.editor = null;
      this.selectedFile = null;
    });
  }

  protected chooseFile(event: Event): void {
    if (event.target instanceof HTMLInputElement) this.selectedFile = event.target.files?.item(0) ?? null;
  }

  protected begin(row: Receipt, action: Action): void {
    this.error.set('');
    this.reason = '';
    this.paymentDate = '';
    this.decision = { row, action };
  }

  protected async apply(): Promise<void> {
    const decision = this.decision;
    if (!decision) return;
    await this.perform(async () => {
      const current = await firstValueFrom(
        this.http.post<Receipt>(this.url('/' + decision.row.id + '/actions'), {
          stamp: decision.row.stamp,
          action: decision.action,
          reason: this.reason || null,
          paymentDate: this.paymentDate || null,
        }),
      );
      this.accept(current);
      this.decision = null;
    });
  }

  protected async download(row: Receipt): Promise<void> {
    await this.perform(async () => {
      const blob = await firstValueFrom(
        this.http.get(this.url('/' + row.id + '/attachment'), { responseType: 'blob' }),
      );
      const objectUrl = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = objectUrl;
      anchor.download = row.reference + '.' + row.attachment;
      anchor.click();
      setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
    });
  }

  protected targetKey(target: { scopeId: number; budgetLineId: string }): string {
    return target.scopeId + ':' + target.budgetLineId;
  }
  protected label(value: number): string {
    return this.currency().format(value);
  }
  protected differences(editor: Editor): number {
    return (this.cents(editor.amount) - this.cents(this.sum(editor.allocations))) / 100;
  }
  protected canPost(row: Receipt): boolean {
    return !!row.attachment && this.cents(this.sum(row.allocations)) === this.cents(row.amount);
  }
  protected status(row: Receipt): string {
    return row.voidedAtUtc
      ? 'voided'
      : row.reimbursedOn
        ? 'reimbursed'
        : row.postedAtUtc
          ? row.isPersonalExpense
            ? 'owed'
            : 'posted'
          : 'draft';
  }

  private accept(row: Receipt): void {
    this.rows.update(rows => [row, ...rows.filter(old => old.id !== row.id)].sort((a, b) => b.id - a.id));
  }
  private url(suffix = ''): string {
    return '/api/economy/receipts/' + this.year() + suffix;
  }
  private sum(items: readonly { amount: number }[]): number {
    return items.reduce((total, item) => total + this.cents(item.amount), 0) / 100;
  }
  private cents(value: number): number {
    return Math.round(value * 100);
  }
  private async perform(task: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await task();
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 409
          ? 'receipts.conflict'
          : error instanceof HttpErrorResponse && [400, 413].includes(error.status)
            ? 'receipts.invalid'
            : error instanceof HttpErrorResponse && error.status === 403
              ? 'receipts.denied'
              : 'receipts.failed',
      );
    } finally {
      this.busy.set(false);
    }
  }
}
