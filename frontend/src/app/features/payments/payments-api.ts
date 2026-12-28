import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export interface Entry {
  id: number;
  festivalYear: number;
  bookingDate: string;
  bankReference: string;
  amount: number;
  bankFee: number;
  note: string | null;
  recordedBy: number;
  recordedAt: string;
  reversedBy: number | null;
  reversedAt: string | null;
  reversalReason: string | null;
}

export interface HostedAttempt {
  id: number;
  transactionId: string;
  provider: string;
  account: string | null;
  memberId: string | null;
  invoiceId: string | null;
  amount: number;
  status: string;
  reviewReason: string | null;
  createdAt: string;
  completedAt: string | null;
  canRelease: boolean;
  manuallyClosedAt: string | null;
  manuallyClosedBy: number | null;
  manualClosureReason: string | null;
}

export interface Register {
  amountPaid: number;
  festivalYear: number | null;
  canRecord: boolean;
  entries: Entry[];
  hostedAttempts?: HostedAttempt[];
}

export interface BankPayment {
  bookingDate: string;
  bankReference: string;
  amount: number | null;
  bankFee: number | null;
  note: string;
}

export interface OutstandingRow {
  id: number;
  name: string;
  signupPrice: number;
  amountPaid: number;
  difference: number;
}
export interface OutstandingReport {
  rows: OutstandingRow[];
  totalDifference: number;
}

@Injectable({ providedIn: 'root' })
export class PaymentsApi {
  private readonly http = inject(HttpClient);

  public register(id: number) {
    return this.http.get<Register>(this.path(id));
  }

  public record(id: number, draft: BankPayment) {
    return this.http.post<{ amountPaid: number; entry: Entry }>(this.path(id), draft);
  }

  public reverse(id: number, paymentId: number, reason: string) {
    return this.http.post<{ amountPaid: number; entry: Entry }>(this.path(id) + '/' + paymentId + '/reverse', {
      reason,
    });
  }

  public releaseHosted(id: number, paymentId: number, invoiceId: string, reason: string) {
    return this.http.post<null>('/api/participants/' + id + '/hosted-payments/' + paymentId + '/release', {
      invoiceId,
      reason,
      confirmedExternallyClosed: true,
    });
  }

  public outstanding() {
    return this.http.get<OutstandingReport>('/api/accounting-overview/outstanding');
  }

  private path(id: number): string {
    return '/api/participants/' + id + '/bank-payments';
  }
}
