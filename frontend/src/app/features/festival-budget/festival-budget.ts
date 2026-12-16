import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router } from '@angular/router';
import { Drawer, Modal, Table, Button, Card, Input, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { FestivalYearService } from '@shared/services/festival-year.service';
import { AuthService, TranslationService } from '@shared/services';
import { BudgetScenariosComponent } from './budget-scenarios';
import { firstValueFrom } from 'rxjs';

import { BUDGET_PRIVILEGES } from '@shared/types/finance-privileges';

export const budgetGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(...BUDGET_PRIVILEGES) || inject(Router).createUrlTree(['/']);

interface Scope {
  id: number;
  nameDanish: string;
  nameEnglish: string | null;
  subcategory: string | null;
  archived: boolean;
}
interface Totals {
  income: number;
  expense: number;
  net: number;
}
interface Line {
  id: string;
  post: string;
  title: string;
  kind: 'income' | 'expense';
  quantity: number;
  unitPrice: number;
  priority: 'required' | 'optional';
  note: string | null;
}
type Stage = 'empty' | 'draft' | 'submitted' | 'approved';
type Command = 'save' | 'submit' | 'withdraw' | 'return' | 'approve' | 'revise' | 'correct';
interface PostSummary {
  name: string;
  approved: Totals | null;
  proposed: Totals | null;
  bookedExpense: number;
}
interface Summary {
  scope: Scope;
  stage: Stage;
  version: number;
  canDraft: boolean;
  posts: PostSummary[];
}
interface Revision {
  number: number;
  version: number;
  action: Command;
  actorId: number;
  atUtc: string;
  note: string | null;
  totals: Totals;
}
interface Budget extends Summary {
  stamp: string | null;
  canReview: boolean;
  approved: Totals;
  proposed: Totals;
  lines: Line[];
  approvedLines: Line[];
  history: Revision[] | null;
}

export function budgetTotals(lines: readonly Line[]): Totals {
  let income = 0;
  let expense = 0;
  for (const row of lines) {
    const cents = row.quantity * Math.round(row.unitPrice * 100);
    if (row.kind === 'income') income += cents;
    else expense += cents;
  }
  return { income: income / 100, expense: expense / 100, net: (income - expense) / 100 };
}

@Component({
  selector: 'app-festival-budget',
  imports: [
    Drawer,
    Modal,
    Table,
    Select,
    SelectChoice,
    FormsModule,
    Button,
    Card,
    Input,
    TranslatePipe,
    BudgetScenariosComponent,
  ],
  templateUrl: './festival-budget.html',
  styleUrl: './festival-budget.scss',
})
export class FestivalBudgetComponent implements OnInit {
  readonly accessPreviewUserId = input<number | null>(null);
  protected readonly isAccessPreview = computed(() => this.accessPreviewUserId() !== null);
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  protected readonly canCompare = computed(
    () => !this.isAccessPreview() && this.auth.hasPrivilege('accounting_view', 'accounting_edit', 'budget_approve'),
  );
  protected readonly showScenarios = signal(false);
  protected readonly scenariosOpened = signal(false);
  protected readonly i18n = inject(TranslationService);
  private readonly festivalYear = inject(FestivalYearService);
  protected readonly year = signal<number | null>(null);
  protected readonly scopes = signal<Summary[]>([]);
  protected readonly overviewRows = computed(() =>
    this.scopes().flatMap(({ scope, posts, stage, version }) =>
      posts.map(post => ({ ...post, scope, stage, version })),
    ),
  );
  protected readonly scopeChoices = computed(() =>
    this.scopes().filter(row => !row.scope.archived || row.stage !== 'empty'),
  );
  protected readonly chosenScope = signal<number | null>(null);
  protected readonly detail = signal<Budget | null>(null);
  protected readonly working = signal<Line[]>([]);
  protected readonly dirty = signal(false);
  protected readonly correcting = signal(false);
  protected readonly busy = signal(false);
  protected readonly conflict = signal(false);
  protected readonly error = signal('');
  protected readonly saved = signal(false);
  protected readonly preview = computed(() => budgetTotals(this.working()));
  protected readonly editable = computed(
    () =>
      !this.isAccessPreview() && !!this.detail()?.canDraft && (this.detail()?.stage === 'draft' || this.correcting()),
  );
  protected readonly totalsFields = ['income', 'expense', 'net'] as const;
  protected editor: Line | null = null;
  protected remove: Line | null = null;
  protected decision: Command | null = null;
  protected note = '';
  private readonly currency = computed(
    () =>
      new Intl.NumberFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        style: 'currency',
        currency: 'DKK',
      }),
  );
  private readonly date = computed(
    () =>
      new Intl.DateTimeFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        timeZone: 'Europe/Copenhagen',
        dateStyle: 'medium',
        timeStyle: 'short',
      }),
  );

  public ngOnInit(): void {
    void this.load();
  }

  protected name(scope: Scope): string {
    return this.i18n.currentLang() === 'en' ? scope.nameEnglish || scope.nameDanish : scope.nameDanish;
  }

  protected amount(value: number): string {
    return this.currency().format(value);
  }

  protected time(value: string): string {
    return this.date().format(new Date(value));
  }

  protected async load(): Promise<void> {
    await this.request(async () => {
      const year = await this.festivalYear.refresh();
      if (!year) {
        this.error.set('festivalBudget.noYear');
        return;
      }
      this.year.set(year);
      this.scopes.set(await firstValueFrom(this.http.get<Summary[]>(this.endpoint())));
      this.chosenScope.set(null);
      this.reset(null);
    });
  }

  protected async select(id: number): Promise<void> {
    await this.request(async () => this.reset(await firstValueFrom(this.http.get<Budget>(this.endpoint(id)))));
  }

  protected back(): void {
    void this.load();
  }

  protected edit(line?: Line, duplicate = false): void {
    if (!this.editable()) return;
    this.editor = line
      ? { ...line, id: duplicate ? crypto.randomUUID() : line.id }
      : {
          id: crypto.randomUUID(),
          post: '',
          title: '',
          kind: 'expense',
          quantity: 1,
          unitPrice: 0,
          priority: 'required',
          note: null,
        };
  }

  protected saveLine(): void {
    const editor = this.editor;
    if (!editor || !editor.post.trim() || !editor.title.trim()) return;
    if (
      !Number.isInteger(editor.quantity) ||
      Math.round(editor.unitPrice * 100) / 100 !== editor.unitPrice ||
      editor.unitPrice * editor.quantity > 1e9
    ) {
      this.error.set('festivalBudget.invalid');
      return;
    }
    this.error.set('');
    const updated = { ...editor, post: editor.post.trim(), title: editor.title.trim() };
    this.working.update(lines =>
      lines.some(row => row.id === updated.id)
        ? lines.map(row => (row.id === updated.id ? updated : row))
        : [...lines, updated],
    );
    this.dirty.set(true);
    this.saved.set(false);
    this.editor = null;
  }

  protected deleteLine(): void {
    this.working.update(lines => lines.filter(row => row.id !== this.remove?.id));
    this.remove = null;
    this.dirty.set(true);
    this.saved.set(false);
  }

  protected confirm(action: Command): void {
    this.note = '';
    this.decision = action;
  }

  protected async change(action: Command): Promise<void> {
    const detail = this.detail();
    if (!detail || this.isAccessPreview()) return;
    await this.request(async () => {
      const updated = await firstValueFrom(
        this.http.put<Budget>(this.endpoint(detail.scope.id), {
          stamp: detail.stamp,
          action,
          note: this.note || null,
          lines: action === 'save' || action === 'submit' || action === 'correct' ? this.working() : null,
        }),
      );
      this.reset(updated);
      this.saved.set(true);
      this.decision = null;
      this.note = '';
    });
  }

  private reset(detail: Budget | null): void {
    this.detail.set(detail);
    this.working.set(detail?.lines ?? []);
    this.dirty.set(false);
    this.correcting.set(false);
    this.saved.set(false);
  }

  private endpoint(scopeId?: number): string {
    const id = this.accessPreviewUserId();
    const prefix = id === null ? '/api/economy/budgets' : `/api/users/${id}/access-preview/budgets`;
    return prefix + '/' + this.year() + (scopeId === undefined ? '' : '/' + scopeId);
  }

  private async request(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.error.set('');
    this.conflict.set(false);
    this.busy.set(true);
    try {
      await action();
    } catch (error) {
      this.conflict.set(error instanceof HttpErrorResponse && error.status === 409);
      this.error.set(
        this.conflict()
          ? 'festivalBudget.conflict'
          : error instanceof HttpErrorResponse && error.status === 403
            ? 'festivalBudget.denied'
            : error instanceof HttpErrorResponse && error.status === 400
              ? 'festivalBudget.invalid'
              : 'festivalBudget.failed',
      );
    } finally {
      this.busy.set(false);
    }
  }
}
