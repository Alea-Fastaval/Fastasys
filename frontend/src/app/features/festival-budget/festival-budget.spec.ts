import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService, TranslationService } from '@shared/services';
import { describe, expect, it, vi } from 'vitest';
import { FestivalBudgetComponent } from './festival-budget';

describe('Budget overview', () => {
  it('shows actual named posts while allowing a proposal for a previously unbudgeted area', async () => {
    TestBed.configureTestingModule({
      imports: [FestivalBudgetComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { hasPrivilege: () => true } },
        {
          provide: TranslationService,
          useValue: { currentLang: signal('da'), translations: signal({}), translate: (key: string) => key },
        },
      ],
    });
    const fixture = TestBed.createComponent(FestivalBudgetComponent);
    const http = TestBed.inject(HttpTestingController);
    const page = fixture.nativeElement as HTMLElement;
    const endpoint = '/api/economy/budgets/2027';
    const shared = { id: 0, nameDanish: 'Fælles poster', nameEnglish: 'Shared', subcategory: null, archived: false };
    const infostand = { ...shared, id: 17, nameDanish: 'Infostand' };

    fixture.detectChanges();
    http.expectOne('/api/signup/status').flush({ conventionStart: '2027-03-24' });
    // The convention setting is resolved before the budget request is made.
    const budgetRequest = await vi.waitFor(() => http.expectOne(endpoint));
    budgetRequest.flush([
      { scope: infostand, canDraft: true, stage: 'empty', version: 0, posts: [] },
      {
        scope: shared,
        canDraft: true,
        stage: 'draft',
        version: 1,
        posts: [
          {
            name: 'Indgang',
            approved: { income: 1000, expense: 0, net: 1000 },
            proposed: { income: 1200, expense: 0, net: 1200 },
          },
          { name: 'Uforudsete udgifter', approved: { income: 0, expense: 0, net: 0 }, proposed: null },
        ],
      },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const rows = await vi.waitFor(() => {
      fixture.detectChanges();
      const rendered = [...page.querySelectorAll('tbody tr')];
      expect(rendered.map(row => row.querySelector('th')?.textContent?.trim())).toEqual([
        'Indgang',
        'Uforudsete udgifter',
      ]);
      return rendered;
    });
    expect(rows[0]?.textContent).toContain('1.000,00');
    expect(rows[0]?.textContent).toContain('1.200,00');
    expect(rows[1]?.textContent).toContain('0,00');
    expect(rows[1]?.textContent).toContain('festivalBudget.removedInProposal');
    expect(page.querySelector('select')?.textContent).toContain('Infostand');

    const select = page.querySelector<HTMLSelectElement>('select[name="scopeId"]');
    if (!select) throw new Error('Missing proposal scope selector');
    select.selectedIndex = [...select.options].findIndex(option => option.textContent === 'Infostand');
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const form = page.querySelector<HTMLFormElement>('form.scope-selector');
    if (!form) throw new Error('Missing proposal form');
    form.dispatchEvent(new Event('submit'));
    http.expectOne(endpoint + '/17').flush({
      scope: infostand,
      canDraft: true,
      canReview: false,
      stage: 'draft',
      version: 0,
      approved: { income: 0, expense: 0, net: 0 },
      lines: [],
      approvedLines: [],
      history: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(page.querySelector('h1')?.textContent).toContain('Infostand');
    http.match(req => req.url.endsWith('.svg')).forEach(req => req.flush('<svg/>'));
    http.verify();
  });
});
