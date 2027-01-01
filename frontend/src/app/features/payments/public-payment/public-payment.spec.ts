import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Location } from '@angular/common';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import en from '../../../../../public/assets/i18n/en.json';
import da from '../../../../../public/assets/i18n/da.json';
import { TranslationService } from '@shared/services';
import { PublicPaymentComponent } from './public-payment';
import { approvedCheckoutUrl, approvedNetsTestUrl, internalPaymentLink, readPaymentToken } from './public-payment-api';

describe('public payment', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<PublicPaymentComponent>;
  let route: { snapshot: { fragment: string | null; data: { paymentDesignPreview?: boolean } } };

  beforeEach(() => {
    localStorage.setItem('fastasys_lang', 'en');
    route = { snapshot: { fragment: 'token=fictional-only', data: {} } };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: route },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.removeItem('fastasys_lang');
    http.verify();
  });

  const show = () => {
    fixture = TestBed.createComponent(PublicPaymentComponent);
    http.expectOne('/assets/i18n/en.json').flush(en);
    fixture.detectChanges();
  };
  const page = () => fixture.nativeElement as HTMLElement;
  const pay = () =>
    [...page().querySelectorAll<HTMLButtonElement>('button')].find(button =>
      button.textContent?.includes('Pay online'),
    );

  it('posts the capability only in the body and removes the fragment from browser history', () => {
    const replace = vi.spyOn(TestBed.inject(Location), 'replaceState');
    show();
    const req = http.expectOne('/api/public/payments/preview');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ token: 'fictional-only' });
    expect(replace).toHaveBeenCalledWith('/payment');
    req.flush({ status: 'unavailable', amount: 350, currency: 'DKK', canPay: false });
    fixture.detectChanges();
    expect(page().textContent).toContain('350.00');
    expect(page().textContent).toContain('Online payment is unavailable');
    expect(pay()?.disabled).toBe(true);
    pay()?.click();
    http.expectNone('/api/public/payments/start');
  });

  it('formats the verified amount in the selected language without changing payment data', () => {
    show();
    http
      .expectOne('/api/public/payments/preview')
      .flush({ status: 'ready', amount: 1234.5, currency: 'DKK', canPay: true });
    fixture.detectChanges();
    expect(page().textContent).toContain('DKK\u00a01,234.50');
    TestBed.inject(TranslationService).setLanguage('da');
    http.expectOne('/assets/i18n/da.json').flush(da);
    fixture.detectChanges();
    expect(page().textContent).toContain('1.234,50\u00a0kr.');
    expect(page().textContent).not.toContain('DKK');
    http.expectNone('/api/public/payments/start');
  });

  it('does not request participant data without a valid fragment', () => {
    route.snapshot.fragment = 'participantId=42';
    show();
    expect(page().textContent).toContain('Online payment is unavailable');
    expect(pay()?.disabled).toBe(true);
    http.expectNone(req => req.url.startsWith('/api/public/payments/'));
  });

  it('shows a settled ledger only from verified server data, without a pay action', () => {
    show();
    http
      .expectOne('/api/public/payments/preview')
      .flush({ status: 'settled', amount: 0, currency: 'DKK', canPay: false });
    fixture.detectChanges();
    expect(page().textContent).toContain('No outstanding balance');
    expect(pay()).toBeUndefined();
  });

  it('does not automatically start again when a request fails', () => {
    show();
    http
      .expectOne('/api/public/payments/preview')
      .flush({ status: 'ready', amount: 350, currency: 'DKK', canPay: true });
    fixture.detectChanges();
    pay()?.click();
    const start = http.expectOne('/api/public/payments/start');
    expect(start.request.body).toEqual({ token: 'fictional-only' });
    start.flush('unavailable', { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect(page().textContent).toContain('Awaiting payment status');
    expect(pay()?.disabled).toBe(true);
    pay()?.click();
    http.expectNone('/api/public/payments/start');
  });

  it('offers the separate Nets test checkout and completes only a simulated receipt', () => {
    show();
    http.expectOne('/api/public/payments/preview').flush({
      status: 'ready',
      amount: 350,
      currency: 'DKK',
      canPay: true,
      simulation: true,
    });
    fixture.detectChanges();
    pay()?.click();
    const testUrl = 'https://test.checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture';
    const summary = {
      lines: [
        { name: 'Festival Partout billet', amount: 250 },
        { name: 'Overnatning alle dage', amount: 100 },
      ],
      total: 350,
      paid: 0,
    };
    http
      .expectOne('/api/public/payments/start')
      .flush({ status: 'ready', simulation: true, amount: 350, checkoutUrl: testUrl, summary });
    fixture.detectChanges();
    expect(page().textContent).toContain('Simulated checkout');
    expect(page().textContent).toContain('Festival Partout billet');
    expect(page().textContent).toContain('Overnatning alle dage');
    expect(page().textContent).toContain('DKK');
    expect(page().querySelector('a')?.getAttribute('href')).toBe(testUrl);
    expect(page().querySelector('a')?.getAttribute('rel')).toBe('noopener noreferrer');
    const click = (label: string) => {
      const button = [...page().querySelectorAll<HTMLButtonElement>('button')].find(item =>
        item.textContent?.includes(label),
      );
      expect(button).toBeTruthy();
      button?.click();
      fixture.detectChanges();
    };
    click('Simulate approved payment');
    expect(page().textContent).toContain('Thank you for your test payment');
    expect(page().textContent).toContain('no receipt was sent');
    expect(page().textContent).toContain('not proof of payment');
    expect(page().textContent).toContain('Festival Partout billet');
    expect(page().textContent).toContain('Overnatning alle dage');
    http.expectNone(req => req.url.startsWith('/api/public/payments/'));
    click('Back to payment');
    http.expectOne('/api/public/payments/preview').flush({
      status: 'ready',
      amount: 350,
      currency: 'DKK',
      canPay: true,
      simulation: true,
    });
    fixture.detectChanges();
    expect(pay()?.disabled).toBe(false);
  });

  it('never sends test users to a live or unrelated checkout and handles cancellation', () => {
    show();
    http
      .expectOne('/api/public/payments/preview')
      .flush({ status: 'ready', amount: 350, currency: 'DKK', canPay: true, simulation: true });
    fixture.detectChanges();
    pay()?.click();
    http.expectOne('/api/public/payments/start').flush({
      status: 'ready',
      simulation: true,
      amount: 350,
      checkoutUrl: 'https://checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture',
    });
    fixture.detectChanges();
    expect(page().querySelector('a')).toBeNull();
    const cancel = [...page().querySelectorAll<HTMLButtonElement>('button')].find(item =>
      item.textContent?.includes('Cancel test payment'),
    );
    expect(cancel).toBeTruthy();
    cancel?.click();
    fixture.detectChanges();
    expect(page().textContent).toContain('Test payment not completed');
    expect(page().textContent).not.toContain('Thank you for your test payment');
    http.expectNone(req => req.url.startsWith('/api/public/payments/'));
  });

  it('development visual preview is explicitly fictional and never calls the API', () => {
    route.snapshot.data.paymentDesignPreview = true;
    route.snapshot.fragment = null;
    show();
    expect(page().textContent).toContain('Preview with fictional details');
    expect(page().textContent).toContain('350.00');
    expect(pay()?.disabled).toBe(true);
    http.expectNone(req => req.url.startsWith('/api/public/payments/'));
  });

  it('polls a pending checkout without creating another invoice and stops on review', () => {
    vi.useFakeTimers();
    try {
      show();
      http.expectOne('/api/public/payments/preview').flush({
        status: 'pending',
        amount: 350,
        currency: 'DKK',
        canPay: false,
      });
      fixture.detectChanges();
      expect(page().textContent).toContain('Preparing your payment window');
      expect(pay()?.disabled).toBe(true);
      vi.advanceTimersByTime(1000);
      const status = http.expectOne('/api/public/payments/status');
      expect(status.request.body).toEqual({ token: 'fictional-only' });
      status.flush({ status: 'pending', amount: 350 });
      vi.advanceTimersByTime(2000);
      http.expectOne('/api/public/payments/status').flush({ status: 'reviewRequired', amount: 350 });
      fixture.detectChanges();
      expect(page().textContent).toContain('Payment needs review');
      vi.advanceTimersByTime(10000);
      http.expectNone('/api/public/payments/status');
      http.expectNone('/api/public/payments/start');
      fixture.destroy();
    } finally {
      vi.useRealTimers();
    }
  });

  it('only accepts the internal payment link and approved HTTPS provider host', () => {
    expect(readPaymentToken('token=abc-_')).toBe('abc-_');
    expect(internalPaymentLink('/payment#token=abc-_')).toBe('/payment#token=abc-_');
    expect(internalPaymentLink('https://external.invalid/payment#token=abc')).toBeNull();
    expect(internalPaymentLink('/payment#token=abc&participant=42')).toBeNull();
    expect(approvedCheckoutUrl('https://foreninglet.dk/main/apiredirectcreditcardwindow/test')).not.toBeNull();
    expect(approvedNetsTestUrl('https://test.checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture')).not.toBeNull();
    expect(approvedNetsTestUrl('https://checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture')).toBeNull();
    expect(
      approvedNetsTestUrl('https://test.checkout.dibspayment.eu.invalid/hostedpaymentpage/?pid=fixture'),
    ).toBeNull();
    for (const bad of [
      'javascript:alert(1)',
      'https://foreninglet.dk.external.invalid/main/apiredirectcreditcardwindow/test',
      'https://user@foreninglet.dk/main/apiredirectcreditcardwindow/test',
      'http://foreninglet.dk/main/apiredirectcreditcardwindow/test',
      'https://foreninglet.dk/main/other/',
    ])
      expect(approvedCheckoutUrl(bad)).toBeNull();
  });
});
