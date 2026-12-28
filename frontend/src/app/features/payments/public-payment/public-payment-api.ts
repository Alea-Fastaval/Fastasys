import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

export type PaymentPreviewStatus = 'unavailable' | 'ready' | 'pending' | 'reviewRequired' | 'settled';

export interface PaymentSummary {
  lines: { name: string | null; amount: number }[];
  total: number;
  paid: number;
}

export interface PaymentPreview {
  status: PaymentPreviewStatus;
  amount: number | null;
  currency: 'DKK';
  canPay: boolean;
  simulation?: boolean;
  summary?: PaymentSummary | null;
}

export interface PaymentStart {
  status: PaymentPreviewStatus;
  checkoutUrl: string | null;
  simulation?: boolean;
  amount?: number | null;
  summary?: PaymentSummary | null;
}

@Injectable({ providedIn: 'root' })
export class PublicPaymentApi {
  private readonly http = inject(HttpClient);

  public preview(token: string): Observable<PaymentPreview> {
    return this.http.post<PaymentPreview>('/api/public/payments/preview', { token }, { cache: 'no-store' });
  }

  public status(token: string): Observable<PaymentStart> {
    return this.http.post<PaymentStart>('/api/public/payments/status', { token }, { cache: 'no-store' });
  }

  public start(token: string): Observable<PaymentStart> {
    return this.http.post<PaymentStart>('/api/public/payments/start', { token }, { cache: 'no-store' });
  }
}

export function readPaymentToken(fragment: string | null): string | null {
  const match = /^token=([A-Za-z0-9_-]{1,1024})$/.exec(fragment ?? '');
  return match?.[1] ?? null;
}

export function internalPaymentLink(value: string | null | undefined): string | null {
  const prefix = '/payment#';
  return value?.startsWith(prefix) && readPaymentToken(value.slice(prefix.length)) ? value : null;
}

// Keep this narrow until the vendor contract for a new provider is reviewed. The server must also validate the link.
export function approvedCheckoutUrl(value: string | null): string | null {
  if (!value) return null;
  try {
    const url = new URL(value);
    return url.origin === 'https://foreninglet.dk' &&
      !url.username &&
      !url.password &&
      !url.hash &&
      !url.search &&
      url.pathname.startsWith('/main/apiredirectcreditcardwindow/') &&
      url.pathname.length > '/main/apiredirectcreditcardwindow/'.length
      ? url.href
      : null;
  } catch {
    return null;
  }
}

// A separately enabled demo is never a real payment destination.
export function approvedNetsTestUrl(value: string | null): string | null {
  if (!value) return null;
  try {
    const url = new URL(value);
    return url.origin === 'https://test.checkout.dibspayment.eu' &&
      !url.username &&
      !url.password &&
      !url.hash &&
      url.pathname === '/hostedpaymentpage/' &&
      url.search.length > 1
      ? url.href
      : null;
  } catch {
    return null;
  }
}
