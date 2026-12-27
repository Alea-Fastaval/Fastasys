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

export interface Register {
  amountPaid: number;
  festivalYear: number | null;
  canRecord: boolean;
  entries: Entry[];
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

  public outstanding() {
    return this.http.get<OutstandingReport>('/api/accounting-overview/outstanding');
  }

  private path(id: number): string {
    return '/api/participants/' + id + '/bank-payments';
  }
}
