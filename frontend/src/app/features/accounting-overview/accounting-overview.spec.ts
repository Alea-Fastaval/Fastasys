import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslationService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { AccountingOverviewComponent, groupAccountingLines } from './accounting-overview';

describe('Accounting overview', () => {
  it('keeps negative support and fractional amounts in the correct group', () => {
    const row = { category: 'Food', name: 'Meal', nameEnglish: null, quantity: 1, amount: 0.1 };
    const result = groupAccountingLines([
      row,
      { ...row, amount: 0.2 },
      { ...row, category: 'FoodSupport', amount: -0.15 },
    ]);
    expect(result.map(group => [group.category, group.sum])).toEqual([
      ['Food', 0.3],
      ['FoodSupport', -0.15],
    ]);
  });

  it('shows distinct charge, payment and sales totals and names the individual sources', () => {
    TestBed.configureTestingModule({
      imports: [AccountingOverviewComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: TranslationService,
          useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
        },
      ],
    });
    const fixture = TestBed.createComponent(AccountingOverviewComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: '/api/accounting-overview' }).flush({
      charges: [{ category: 'Donations', name: 'Rig onkel 500', nameEnglish: null, quantity: 2, amount: 1000 }],
      chargeTotal: 1000,
      recordedParticipantPayments: 750,
      sales: [{ category: 'Cafe', name: 'Cake', nameEnglish: null, quantity: 2, amount: 46.5 }],
      recordedSalesTotal: 46.5,
    });
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    expect([...page.querySelectorAll('.summary strong')].map(e => e.textContent?.replace(/\s/g, ''))).toEqual([
      'DKK1,000.00',
      'DKK750.00',
      'DKK46.50',
    ]);
    const tables = [...page.querySelectorAll('app-table')];
    expect(tables).toHaveLength(2);
    expect(tables[0].querySelector('tbody')?.textContent).toContain('Rig onkel 500');
    expect(tables[1].querySelector('tbody')?.textContent).toContain('Cake');
    expect(page.textContent).toContain('Cafe');
    expect(page.textContent).toContain('Cake');
    http
      .match('assets/fill/reload.svg')
      .forEach(request => request.flush('<svg xmlns="http://www.w3.org/2000/svg"></svg>'));
    http.verify();
  });
});
