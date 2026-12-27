import { DOCUMENT, Location } from '@angular/common';
import { Component, DestroyRef, computed, inject, isDevMode, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { Button, Card, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { canOpenDevelopmentPreview } from '@shared/utils/development-preview';
import {
  approvedCheckoutUrl,
  approvedNetsTestUrl,
  PublicPaymentApi,
  readPaymentToken,
  type PaymentPreview,
  type PaymentSummary,
} from './public-payment-api';

const unavailable: PaymentPreview = { status: 'unavailable', amount: null, currency: 'DKK', canPay: false };

@Component({
  selector: 'app-public-payment',
  imports: [Button, Card, Select, SelectChoice, TranslatePipe],
  templateUrl: './public-payment.html',
  styleUrl: './public-payment.scss',
})
export class PublicPaymentComponent {
  private readonly api = inject(PublicPaymentApi);
  private readonly route = inject(ActivatedRoute);
  private readonly location = inject(Location);
  private readonly document = inject(DOCUMENT);
  private readonly translation = inject(TranslationService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly token = readPaymentToken(this.route.snapshot.fragment);

  protected readonly designPreview = this.route.snapshot.data['paymentDesignPreview'] === true;
  protected readonly lang = this.translation.currentLang;
  protected readonly payment = signal<PaymentPreview | null>(null);
  protected readonly starts = signal(false);
  protected readonly startUnknown = signal(false);
  protected readonly failed = signal(false);
  protected readonly canRetry = this.token !== null;
  private readonly simulationPermitted = canOpenDevelopmentPreview(true, isDevMode(), this.document.location.hostname);
  protected readonly simulation = signal<{
    amount: number;
    demoUrl: string | null;
    summary?: PaymentSummary | null;
  } | null>(null);
  protected readonly simulationResult = signal<'checkout' | 'approved' | 'declined' | 'cancelled'>('checkout');
  protected readonly orderSummary = computed(() => {
    const test = this.simulation();
    return test ? test.summary : this.payment()?.summary;
  });

  protected readonly canPay = computed(() => {
    const payment = this.payment();
    return (
      !this.designPreview &&
      !this.starts() &&
      !this.startUnknown() &&
      this.token !== null &&
      payment?.status === 'ready' &&
      payment.canPay === true &&
      (payment.simulation !== true || this.simulationPermitted) &&
      payment.currency === 'DKK' &&
      typeof payment.amount === 'number' &&
      payment.amount > 0
    );
  });

  constructor() {
    // Don't retain the bearer link in the address bar, browser history or a subsequent navigation.
    // Reloading the page after this requires reopening the original email link.
    if (this.route.snapshot.fragment !== null) {
      this.location.replaceState(this.designPreview ? '/internal/payment-preview' : '/payment');
    }
    if (this.designPreview) {
      this.payment.set({ ...unavailable, amount: 350 });
    } else {
      this.load();
    }
  }

  protected formatAmount(amount: number): string {
    return new Intl.NumberFormat(this.lang() === 'da' ? 'da-DK' : 'en-GB', {
      style: 'currency',
      currency: 'DKK',
      currencyDisplay: 'code',
    }).format(amount);
  }

  protected changeLanguage(language: unknown): void {
    if (language === 'da' || language === 'en') this.translation.setLanguage(language);
  }

  protected load(): void {
    if (this.designPreview || this.starts()) return;
    this.simulation.set(null);
    this.simulationResult.set('checkout');
    this.failed.set(false);
    this.startUnknown.set(false);
    if (!this.token) {
      this.payment.set(unavailable);
      return;
    }
    this.payment.set(null);
    this.api
      .preview(this.token)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          if (
            result.currency !== 'DKK' ||
            (result.amount !== null && (!Number.isFinite(result.amount) || result.amount < 0))
          ) {
            this.failed.set(true);
            this.payment.set(unavailable);
            return;
          }
          this.payment.set(result);
        },
        error: () => {
          this.failed.set(true);
          this.payment.set(unavailable);
        },
      });
  }

  protected completeSimulation(outcome: 'approved' | 'declined' | 'cancelled'): void {
    if (!this.simulationPermitted || !this.simulation() || this.simulationResult() !== 'checkout') return;
    // Explicitly a local UI outcome, not a payment provider callback or a write to the real ledger.
    this.simulationResult.set(outcome);
  }

  protected start(): void {
    if (!this.canPay() || !this.token) return;
    this.starts.set(true);
    this.api
      .start(this.token)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          this.starts.set(false);
          if (result.simulation === true) {
            if (
              this.simulationPermitted &&
              this.payment()?.simulation === true &&
              result.status === 'ready' &&
              typeof result.amount === 'number' &&
              Number.isFinite(result.amount) &&
              result.amount > 0
            ) {
              this.simulation.set({
                amount: result.amount,
                demoUrl: approvedNetsTestUrl(result.checkoutUrl),
                summary: result.summary,
              });
              this.simulationResult.set('checkout');
            } else {
              this.startUnknown.set(true);
            }
            return;
          }
          const checkout =
            result.status === 'ready' || result.status === 'pending' ? approvedCheckoutUrl(result.checkoutUrl) : null;
          if (checkout) {
            this.document.location.assign(checkout);
            return;
          }
          this.startUnknown.set(true);
        },
        error: () => {
          // A lost response could mean an invoice already exists. Never start automatically a second time.
          this.starts.set(false);
          this.startUnknown.set(true);
        },
      });
  }
}
