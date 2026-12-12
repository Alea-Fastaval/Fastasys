import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslationService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { ScenarioBallotPrint, ballotUrlQr, printBallotPages } from './scenario-ballot-print';

describe('Printable scenario ballots', () => {
  it('paginates without losing or duplicating a code', () => {
    const codes = Array.from({ length: 19 }, (_, id) => `CODE-${id}`);
    const sheets = printBallotPages(codes);
    expect(sheets.map(sheet => sheet.length)).toEqual([4, 4, 4, 4, 3]);
    expect(sheets.flat()).toEqual(codes);
    expect(printBallotPages([])).toEqual([]);
  });

  it('prints every code once, with the same public QR and a manual fallback on every ballot', () => {
    TestBed.configureTestingModule({
      imports: [ScenarioBallotPrint],
      providers: [
        {
          provide: TranslationService,
          useValue: { translations: signal({}), translate: (key: string) => key },
        },
      ],
    });
    const fixture = TestBed.createComponent(ScenarioBallotPrint);
    const votingUrl = 'https://fastasys.example.test/scenario-vote';
    const codes = ['ABCD-EFGH-JKLM-NPQR', 'ABCD-EFGH-JKLM-NPQS'];
    fixture.componentRef.setInput('batch', {
      codes,
      title: 'Skrønen',
      englishTitle: 'The Tall Tale',
      expires: '2027-03-28T14:00',
      votingUrl,
    });
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    expect([...page.querySelectorAll('.code')].map(code => code.textContent?.trim())).toEqual(codes);
    expect([...page.querySelectorAll('.url')].map(url => url.textContent?.trim())).toEqual([votingUrl, votingUrl]);
    expect([...page.querySelectorAll('img')].map(img => img.getAttribute('src'))).toEqual([
      ballotUrlQr(votingUrl),
      ballotUrlQr(votingUrl),
    ]);
    expect(ballotUrlQr(votingUrl)).toMatch(/^data:image\/gif;base64,/);
    expect(page.textContent).toContain('Skrønen');
    expect(page.textContent).toContain('The Tall Tale');
    expect(page.textContent).toContain('2027-03-28 14:00');
  });
});
