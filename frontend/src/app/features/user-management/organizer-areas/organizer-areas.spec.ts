import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslationService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { OrganizerAreasComponent } from './organizer-areas';

describe('Organizer areas', () => {
  it('uses the central year and saves area and annual details in one operation', async () => {
    TestBed.configureTestingModule({
      imports: [OrganizerAreasComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: TranslationService,
          useValue: { currentLang: signal('da'), translations: signal({}), translate: (key: string) => key },
        },
      ],
    });
    const fixture = TestBed.createComponent(OrganizerAreasComponent);
    const http = TestBed.inject(HttpTestingController);
    const page = fixture.componentInstance;
    const endpoint = '/api/organizer-areas';
    const row = {
      area: { id: 8, nameDanish: 'Baren', nameEnglish: null, subcategory: null, areaEmail: null },
      assignment: null,
      budgetStage: 'approved' as const,
      approvedRevision: 1,
      canRemove: false,
    };
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: endpoint }).flush({ year: 2027, rows: [row] });
    http.expectOne(endpoint + '/people').flush([{ id: 42, name: 'Testperson' }]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(page.year()).toBe(2027);
    expect((fixture.nativeElement as HTMLElement).querySelectorAll('table').length).toBe(1);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('festivalBudget.stage.approved');
    page.editArea(row);
    if (!page.editor) throw new Error('Editor did not open');
    page.editor.input.hagContacts = [{ userId: 42, name: null }];
    page.editor.input.organizers = [{ userId: 42, name: null }];
    const save = page.saveArea();
    const request = http.expectOne({ method: 'PUT', url: endpoint + '/8' });
    expect(request.request.body.organizerUserIds).toEqual([42]);
    request.flush({});
    await Promise.resolve();
    http.expectOne({ method: 'GET', url: endpoint }).flush({ year: 2027, rows: [row] });
    await save;
    page.beginRemoval(row);
    page.confirmation = row.area.nameDanish;
    await page.removeArea();
    http.expectNone(endpoint + '/8/remove');
    http.match(req => req.url.endsWith('.svg')).forEach(req => req.flush('<svg/>'));
    http.verify();
  });
});
