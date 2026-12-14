import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslationService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { OrganizerAreasComponent } from './organizer-areas';

describe('Organizer areas', () => {
  it('updates annual details without overwriting the organizer area', async () => {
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
    const component = fixture.componentInstance;
    const endpoint = '/api/organizer-areas';
    const row = {
      area: { id: 8, nameDanish: 'Baren', nameEnglish: null, subcategory: null, areaEmail: null, isArchived: false },
      assignment: null,
    };
    component.year.set(2027);
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: endpoint + '?year=2027' }).flush([row]);
    http.expectOne({ method: 'GET', url: endpoint + '/people' }).flush([{ id: 42, name: 'Testperson' }]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Baren');
    component.rows.set([
      {
        ...row,
        assignment: {
          hagContacts: [
            { userId: 42, name: null },
            { userId: null, name: 'Eksempel HA' },
          ],
          areaLeads: [],
          budgetSubmitted: false,
          notes: null,
        },
      },
      { ...row, area: { ...row.area, id: 9, nameDanish: 'Arkiveret område', isArchived: true } },
    ]);
    expect(component.assignments().map(group => [group.name, group.rows.map(item => item.area.nameDanish)])).toEqual([
      ['Eksempel HA', ['Baren']],
      ['Testperson', ['Baren']],
    ]);
    component.editYear(row);
    const editor = component.yearEditor;
    if (!editor) throw new Error('The year editor did not open');
    editor.input.areaLeads = [
      { userId: 42, name: null },
      { userId: null, name: 'Anden ansvarlig' },
    ];
    const save = component.saveYear();
    const update = http.expectOne({ method: 'PUT', url: endpoint + '/8/years/2027' });
    expect(update.request.body).toMatchObject({
      areaLeads: [{ userId: 42 }, { name: 'Anden ansvarlig' }],
      budgetSubmitted: false,
    });
    expect(update.request.body).not.toHaveProperty('nameDanish');
    update.flush({});
    await Promise.resolve();
    http.expectOne({ method: 'GET', url: endpoint + '?year=2027' }).flush([row]);
    await save;
    http.match(req => req.method === 'GET' && req.url.endsWith('.svg')).forEach(req => req.flush('<svg/>'));
    http.verify();
  });
});
