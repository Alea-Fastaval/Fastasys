import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService, TranslationService } from '@shared/services';
import { assert, describe, expect, it } from 'vitest';
import { ScenarioBallotComponent, ScenarioJuryComponent } from './scenario-voting';

const mockTranslations = { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key };

describe('Scenario voting', () => {
  it('lets a voter review a scenario and deliberately cast No without putting the code in the URL', async () => {
    TestBed.configureTestingModule({
      imports: [ScenarioBallotComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: TranslationService, useValue: mockTranslations },
      ],
    });
    const fixture = TestBed.createComponent(ScenarioBallotComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    const input = page.querySelector<HTMLInputElement>('#scenario-vote-code');
    assert(input);
    input.value = 'ABCD-EFGH-JKLM-NPQR';
    input.dispatchEvent(new Event('input'));
    page.querySelector('form')?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    const inspect = http.expectOne({ method: 'POST', url: '/api/scenario-voting/inspect' });
    expect(inspect.request.body).toEqual({ code: input.value });
    inspect.flush({ title: 'Skyggen', titleEnglish: 'The Shadow' });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(page.querySelector('h2')?.textContent).toContain('The Shadow');
    const no = page.querySelectorAll<HTMLInputElement>('input[type=radio]')[1];
    assert(no);
    no.click();
    page.querySelector('form')?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    const cast = http.expectOne({ method: 'POST', url: '/api/scenario-voting/cast' });
    expect(cast.request.body).toEqual({ code: input.value, choice: false });
    cast.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    expect(page.querySelector('[role=status]')?.textContent).toContain('scenarioVoting.confirmed');
    http.verify();
  });

  it('shows jury results and uncast counts without exposing issuance controls to non-admins', () => {
    TestBed.configureTestingModule({
      imports: [ScenarioJuryComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: TranslationService, useValue: mockTranslations },
        { provide: AuthService, useValue: { hasPrivilege: () => false } },
      ],
    });
    const fixture = TestBed.createComponent(ScenarioJuryComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http
      .expectOne('/api/scenario-voting/results')
      .flush([{ id: 2, title: 'Skyggen', titleEnglish: 'The Shadow', issued: 10, yes: 6, no: 3 }]);
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    expect([...page.querySelectorAll('tbody td')].map(cell => cell.textContent?.trim())).toEqual([
      'The Shadow',
      '10',
      '6',
      '3',
      '1',
    ]);
    expect(page.querySelector('form')).toBeNull();
    http.verify();
  });
});
