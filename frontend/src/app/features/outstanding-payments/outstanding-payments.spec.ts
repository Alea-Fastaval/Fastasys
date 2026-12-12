import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService, TranslationService } from '@shared/services';
import { assert, describe, expect, it } from 'vitest';
import { OutstandingPaymentsComponent } from './outstanding-payments';

describe('Outstanding payments', () => {
  it('shows the five fields and filters by ID without changing the report total', () => {
    TestBed.configureTestingModule({
      imports: [OutstandingPaymentsComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AuthService, useValue: { hasPrivilege: () => false } },
        {
          provide: TranslationService,
          useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
        },
      ],
    });
    const fixture = TestBed.createComponent(OutstandingPaymentsComponent);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne({ method: 'GET', url: '/api/accounting-overview/outstanding' }).flush({
      rows: [
        { id: 21, name: 'Fictional volunteer', signupPrice: 125.5, amountPaid: 50, difference: 75.5 },
        { id: 31, name: 'Second person', signupPrice: 40, amountPaid: 15, difference: 25 },
      ],
      totalDifference: 100.5,
    });
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    expect(
      [...page.querySelectorAll('tbody tr:first-child td')].map(td => td.textContent?.trim().replace(/\s/g, '')),
    ).toEqual(['21', 'Fictionalvolunteer', 'DKK125.50', 'DKK50.00', 'DKK75.50']);
    expect(page.querySelector('tbody a')).toBeNull();
    const search = page.querySelector<HTMLInputElement>('#outstanding-search');
    assert(search);
    search.value = '31';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(page.querySelectorAll('tbody tr')).toHaveLength(1);
    expect(page.querySelector('tbody')?.textContent).toContain('Second person');
    expect(page.querySelector('.balance')?.textContent?.replace(/\s/g, '')).toBe('DKK100.50');
    http.verify();
  });
});
