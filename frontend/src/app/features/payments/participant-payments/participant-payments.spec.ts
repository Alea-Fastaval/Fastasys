import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { TranslationService } from '@shared/services';
import { describe, expect, it, vi } from 'vitest';
import { ParticipantPaymentsComponent } from './participant-payments';

@Component({
  imports: [ParticipantPaymentsComponent],
  template: `<app-participant-payments [participantId]="123" (updated)="updated($event)" />`,
})
class PaymentsHost {
  readonly updated = vi.fn();
}

describe('Participant payments', () => {
  it('records a bank transfer and returns the receipt to the participant card', async () => {
    TestBed.configureTestingModule({
      imports: [PaymentsHost],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: TranslationService,
          useValue: { currentLang: signal('da'), translations: signal({}), translate: (key: string) => key },
        },
      ],
    });
    const fixture = TestBed.createComponent(PaymentsHost);
    const updated = fixture.componentInstance.updated;
    const controller = TestBed.inject(HttpTestingController);
    const page = fixture.nativeElement as HTMLElement;
    const endpoint = '/api/participants/123/bank-payments';
    fixture.detectChanges();
    await fixture.whenStable();
    controller.expectNone(endpoint);
    const open = page.querySelector<HTMLButtonElement>('button[aria-expanded]');
    if (!open) throw new Error('Missing payments button');
    open.click();
    controller.expectOne(endpoint).flush({ amountPaid: 0, festivalYear: 2027, canRecord: true, entries: [] });
    await fixture.whenStable();
    fixture.detectChanges();

    const set = (name: string, value: string) => {
      const field = page.querySelector<HTMLInputElement>('input[name="' + name + '"]');
      if (!field) throw new Error('Missing field ' + name);
      field.value = value;
      field.dispatchEvent(new Event('input'));
      field.dispatchEvent(new Event('change'));
    };
    set('bookingDate', '2026-12-01');
    set('bankReference', 'BANK-123');
    set('amount', '500');
    set('fee', '2.5');
    await fixture.whenStable();
    fixture.detectChanges();
    const form = page.querySelector('form');
    if (!form) throw new Error('Missing transfer form');
    form.dispatchEvent(new Event('submit'));
    const req = controller.expectOne({ method: 'POST', url: endpoint });
    expect(req.request.body).toEqual({
      bookingDate: '2026-12-01',
      bankReference: 'BANK-123',
      amount: 500,
      bankFee: 2.5,
      note: '',
    });
    req.flush({});
    const reread = await vi.waitFor(() => controller.expectOne({ method: 'GET', url: endpoint }));
    reread.flush({
      amountPaid: 500,
      festivalYear: 2027,
      canRecord: true,
      entries: [
        {
          id: 1,
          festivalYear: 2027,
          bookingDate: '2026-12-01',
          bankReference: 'BANK-123',
          amount: 500,
          bankFee: 2.5,
          note: null,
          recordedAt: '2026-12-14T08:30:00Z',
          recordedBy: 22,
          reversedAt: null,
          reversedBy: null,
          reversalReason: null,
        },
      ],
    });
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(page.querySelector('tbody')?.textContent).toContain('BANK-123');
    });
    expect(updated).toHaveBeenCalledOnce();
    controller.verify();
  });
  it('requires explicit external closure confirmation and a reason before releasing a known invoice', async () => {
    TestBed.configureTestingModule({
      imports: [PaymentsHost],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: TranslationService,
          useValue: { currentLang: signal('da'), translations: signal({}), translate: (key: string) => key },
        },
      ],
    });
    const fixture = TestBed.createComponent(PaymentsHost);
    const http = TestBed.inject(HttpTestingController);
    const page = fixture.nativeElement as HTMLElement;
    const endpoint = '/api/participants/123/bank-payments';
    const releaseEndpoint = '/api/participants/123/hosted-payments/42/release';
    const state = {
      amountPaid: 50,
      festivalYear: 2027,
      canRecord: true,
      entries: [],
      hostedAttempts: [
        {
          id: 42,
          transactionId: 'FS-fixture',
          provider: 'ForeningLet',
          account: 'old-account',
          memberId: '321',
          invoiceId: '456',
          amount: 600,
          status: 'Pending',
          reviewReason: 'providerChanged',
          createdAt: '2026-12-26T14:30:00Z',
          completedAt: null,
          canRelease: true,
          manuallyClosedAt: null,
          manuallyClosedBy: null,
          manualClosureReason: null,
        },
      ],
    };
    fixture.detectChanges();
    await fixture.whenStable();
    const open = page.querySelector<HTMLButtonElement>('button[aria-expanded]');
    if (!open) throw new Error('Missing payments button');
    open.click();
    http.expectOne(endpoint).flush(state);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(page.textContent).toContain('ForeningLet');
    expect(page.textContent).toContain('456');
    const release = [...page.querySelectorAll('button')].find(button =>
      button.textContent?.includes('participantPayments.hostedRelease'),
    );
    if (!release) throw new Error('Missing hosted release button');
    release.click();
    fixture.detectChanges();
    const component = fixture.debugElement.query(By.directive(ParticipantPaymentsComponent)).componentInstance as {
      release: () => Promise<void>;
      releaseConfirmed: boolean;
      reason: string;
    };
    component.reason = 'Verified in provider portal';
    await component.release();
    http.expectNone(releaseEndpoint);
    component.releaseConfirmed = true;
    const pending = component.release();
    const req = http.expectOne({ method: 'POST', url: releaseEndpoint });
    expect(req.request.body).toEqual({
      invoiceId: '456',
      confirmedExternallyClosed: true,
      reason: 'Verified in provider portal',
    });
    req.flush(null);
    const refresh = await vi.waitFor(() => http.expectOne(endpoint));
    refresh.flush({
      ...state,
      hostedAttempts: [{ ...state.hostedAttempts[0], canRelease: false, manuallyClosedAt: '2026-12-26T14:31:00Z' }],
    });
    await pending;
    fixture.detectChanges();
    expect(page.textContent).toContain('participantPayments.hostedClosed');
    expect(fixture.componentInstance.updated).not.toHaveBeenCalled(); // no participant money was posted
    http.verify();
  });
});
