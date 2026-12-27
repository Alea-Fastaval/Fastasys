import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export interface Scope {
  id: number;
  nameDanish: string;
  nameEnglish: string | null;
  subcategory: string | null;
  archived: boolean;
}
export interface Totals {
  income: number;
  expense: number;
  net: number;
}
export interface Line {
  id: string;
  post: string;
  title: string;
  kind: 'income' | 'expense';
  quantity: number;
  unitPrice: number;
  priority: 'required' | 'optional';
  note: string | null;
}
export type Stage = 'empty' | 'draft' | 'submitted' | 'approved';
export type Command = 'save' | 'submit' | 'withdraw' | 'return' | 'approve' | 'revise' | 'correct';
export interface PostSummary {
  name: string;
  approved: Totals | null;
  proposed: Totals | null;
  bookedExpense: number;
}
export interface Summary {
  scope: Scope;
  stage: Stage;
  version: number;
  canDraft: boolean;
  posts: PostSummary[];
}
export interface Revision {
  number: number;
  version: number;
  action: Command;
  actorId: number;
  atUtc: string;
  note: string | null;
  totals: Totals;
}
export interface Budget extends Summary {
  stamp: string | null;
  canReview: boolean;
  approved: Totals;
  proposed: Totals;
  lines: Line[];
  approvedLines: Line[];
  history: Revision[] | null;
}

export interface Target {
  scopeId: number;
  budgetLineId: string;
  post: string;
  title: string;
  owner: string | null;
}
export interface Receipt {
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
export type Action = 'post' | 'void' | 'reimburse';

export interface Owner {
  da: string;
  en: string | null;
}
export interface Post {
  scopeId: number;
  name: string;
  owner: Owner | null;
  budgetIncome: number | null;
  budgetExpense: number | null;
  bookedExpense: number | null;
}
export interface ScenarioLine {
  scopeId: number;
  id: string;
  title: string;
  post: string;
  kind: 'income' | 'expense';
  quantity: number;
  unitPrice: number;
  owner: Owner | null;
}
export interface Year {
  year: number;
  hasApprovedBudget: boolean;
  receiptCount: number;
  manualBankPayments: number | null;
  posts: Post[];
  scenarioLines: ScenarioLine[];
}
export interface Overview {
  activeYear: number | null;
  years: Year[];
}
export interface ScenarioBaseline {
  activeYear: number | null;
  baselineYear: number | null;
  hasBaseline: boolean;
  approvedActiveNet: number | null;
  lines: ScenarioLine[];
}

export interface AccountingLine {
  category: string;
  name: string;
  nameEnglish: string | null;
  quantity: number;
  amount: number;
}
export interface AccountingReport {
  charges: AccountingLine[];
  chargeTotal: number;
  recordedParticipantPayments: number;
  sales: AccountingLine[];
  recordedSalesTotal: number;
}
type ReceiptDraft = Pick<Receipt, 'date' | 'description' | 'purchaser' | 'note' | 'amount' | 'isPersonalExpense'> & {
  stamp: string | null;
  allocations: Pick<Receipt['allocations'][number], 'scopeId' | 'budgetLineId' | 'amount'>[];
};

@Injectable({ providedIn: 'root' })
export class FinanceApi {
  private readonly http = inject(HttpClient);

  public budgets(year: number | null) {
    return this.http.get<Summary[]>(this.budgetUrl(year));
  }

  public budget(year: number | null, scopeId: number) {
    return this.http.get<Budget>(this.budgetUrl(year, scopeId));
  }

  public changeBudget(
    year: number | null,
    scopeId: number,
    input: { stamp: string | null; action: Command; note: string | null; lines: Line[] | null },
  ) {
    return this.http.put<Budget>(this.budgetUrl(year, scopeId), input);
  }

  public receipts(year: number | null) {
    return this.http.get<Receipt[]>(this.receiptUrl(year));
  }

  public receiptTargets(year: number | null) {
    return this.http.get<Target[]>(this.receiptUrl(year, '/budget-lines'));
  }

  public saveReceipt(year: number | null, id: number | null, input: ReceiptDraft) {
    return id === null
      ? this.http.post<Receipt>(this.receiptUrl(year), input)
      : this.http.put<Receipt>(this.receiptUrl(year, '/' + id), input);
  }

  public attachReceipt(year: number | null, id: number, form: FormData) {
    return this.http.post<Receipt>(this.receiptUrl(year, '/' + id + '/attachment'), form);
  }

  public changeReceipt(
    year: number | null,
    id: number,
    input: { stamp: string; action: Action; reason: string | null; paymentDate: string | null },
  ) {
    return this.http.post<Receipt>(this.receiptUrl(year, '/' + id + '/actions'), input);
  }

  public downloadReceipt(year: number | null, id: number) {
    return this.http.get(this.receiptUrl(year, '/' + id + '/attachment'), { responseType: 'blob' });
  }

  public overview() {
    return this.http.get<Overview>('/api/economy/overview');
  }

  public scenarioBaseline() {
    return this.http.get<ScenarioBaseline>('/api/economy/overview/scenario-baseline');
  }

  public accounting() {
    return this.http.get<AccountingReport>('/api/accounting-overview');
  }

  private budgetUrl(year: number | null, scopeId?: number): string {
    return '/api/economy/budgets/' + year + (scopeId === undefined ? '' : '/' + scopeId);
  }
  private receiptUrl(year: number | null, suffix = ''): string {
    return '/api/economy/receipts/' + year + suffix;
  }
}
