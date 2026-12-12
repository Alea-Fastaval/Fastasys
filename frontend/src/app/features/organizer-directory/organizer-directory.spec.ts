import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { AuthService, TranslationService } from '@shared/services';
import { assert, describe, expect, it } from 'vitest';
import { OrganizerDirectoryComponent } from './organizer-directory';

const data = [
  { id: 1, name: 'Anna', areaId: 7, area: 'Mad', areaEnglish: 'Food', title: 'Kitchen lead', reportsToId: null },
  { id: 2, name: 'Bo', areaId: 7, area: 'Mad', areaEnglish: 'Food', title: 'Cook', reportsToId: 1 },
  { id: 3, name: 'Cita', areaId: null, area: null, areaEnglish: null, title: null, reportsToId: null },
];

function setup(mayEdit: boolean) {
  TestBed.configureTestingModule({
    imports: [OrganizerDirectoryComponent],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      { provide: AuthService, useValue: { hasPrivilege: () => mayEdit } },
      {
        provide: TranslationService,
        useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
      },
    ],
  });
  const fixture = TestBed.createComponent(OrganizerDirectoryComponent);
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();
  http.expectOne({ method: 'GET', url: '/api/organizer-directory' }).flush(data);
  fixture.detectChanges();
  return { fixture, http, page: fixture.nativeElement as HTMLElement };
}

describe('Organizer directory', () => {
  it('groups staff by the localized area; links the supervisor; filters by role without granting editing', () => {
    const { fixture, http, page } = setup(false);
    expect([...page.querySelectorAll('section h2')].map(heading => heading.textContent)).toEqual([
      'Food',
      'organizerDirectory.noArea',
    ]);
    const boRow = [...page.querySelectorAll('tbody tr')].find(row => row.textContent?.includes('Bo'));
    expect(boRow?.querySelector('a[href="/participants/1"]')?.textContent).toBe('Anna');
    expect(page.querySelector('button[aria-label*="organizerDirectory.edit"]')).toBeNull();

    const search = page.querySelector<HTMLInputElement>('#organizer-search');
    assert(search);
    search.value = 'cook';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(page.querySelectorAll('tbody tr')).toHaveLength(1);
    expect(page.querySelector('tbody tr')?.textContent).toContain('Bo');
    http.verify();
  });

  it('lets an editor submit only the role title and selected reporting line; preserves the draft on rejection', () => {
    const { fixture, http, page } = setup(true);
    const edit = page.querySelector<HTMLButtonElement>('button[aria-label$=": Bo"]');
    assert(edit);
    edit.click();
    fixture.detectChanges();
    const form = page.querySelector('form');
    assert(form);
    form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    const put = http.expectOne({ method: 'PUT', url: '/api/organizer-directory/2' });
    expect(put.request.body).toEqual({ title: 'Cook', reportsToId: 1 });
    put.flush({ code: 'reportingCycle' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(page.querySelector('form [role="alert"]')?.textContent).toContain('reportingCycle');
    expect(page.querySelector('form')).not.toBeNull();
    http.verify();
  });
});
