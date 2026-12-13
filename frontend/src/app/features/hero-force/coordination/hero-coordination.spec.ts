import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslationService } from '@shared/services';
import { assert, describe, expect, it } from 'vitest';
import { HeroCoordinationComponent } from './hero-coordination';

const base = '/api/hero-force/coordination';
const shifts = [
  { id: 1, title: 'Coffee', maxParticipants: 1, availabilityCategoryId: 7, categoryName: 'Kaffe' },
  { id: 2, title: 'Tea', maxParticipants: 2, availabilityCategoryId: null, categoryName: 'Legacy' },
].map(row => ({ ...row, startTime: '2027-03-25T10:00:00Z', endTime: '2027-03-25T12:00:00Z' }));

function fixture(empty = false) {
  TestBed.configureTestingModule({
    imports: [HeroCoordinationComponent],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      {
        provide: TranslationService,
        useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
      },
    ],
  });
  const component = TestBed.createComponent(HeroCoordinationComponent);
  component.detectChanges();
  const http = TestBed.inject(HttpTestingController);
  http.expectOne({ method: 'GET', url: base }).flush({
    categories: [{ id: 7, nameDanish: 'Kaffe', nameEnglish: 'Cafe' }],
    shifts: empty ? [] : shifts,
    availability: empty
      ? []
      : [{ participantId: 3, name: 'Taylor', categoryId: null, date: '2027-03-25', period: 'Morning' }],
    assignments: empty ? [] : [{ shiftId: 1, participantId: 4, name: 'Bill' }],
  });
  component.detectChanges();
  return { component, http, page: component.nativeElement as HTMLElement };
}

describe('Hero Force coordination', () => {
  it('shows contextual localized empty states in both tables', async () => {
    const { component, http, page } = fixture(true);
    await component.whenStable();
    const [staffing, availability] = page.querySelectorAll('nz-table');
    expect(staffing.querySelector('nz-embed-empty')?.textContent).toContain('heroCoordination.noShifts');
    expect(availability.querySelector('nz-embed-empty')?.textContent).toContain('heroCoordination.noAvailability');
    http.verify();
  });

  it('distinguishes availability from assigned helpers and filters out fully staffed shifts', () => {
    const { component, http, page } = fixture();
    const [staffing, availability] = page.querySelectorAll('nz-table');
    expect(staffing.textContent).toContain('1 / 1');
    expect(staffing.textContent).toContain('0 / 2');
    expect(availability.textContent).toContain('Taylor');
    expect(availability.textContent).toContain('heroCoordination.any');
    page.querySelector<HTMLInputElement>('input[type=checkbox]')?.click();
    component.detectChanges();
    expect(staffing.querySelectorAll('tbody tr')).toHaveLength(1);
    expect(staffing.textContent).toContain('Tea');
    http.verify();
  });

  it('sends an assignment only for the selected shift and reports a staffing conflict', async () => {
    const { component, http, page } = fixture();
    page.querySelector<HTMLButtonElement>('button[aria-label$=": Tea"]')?.click();
    component.detectChanges();
    await component.whenStable();
    const id = page.querySelector<HTMLInputElement>('input[name=participantId]');
    assert(id);
    id.value = '3';
    id.dispatchEvent(new Event('input'));
    id.form?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    const request = http.expectOne({ method: 'PUT', url: base + '/shifts/2/assignments' });
    expect(request.request.body).toEqual({ participantId: 3 });
    request.flush({ code: 'overlap' }, { status: 409, statusText: 'Conflict' });
    component.detectChanges();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('heroCoordination.overlap');
    http.verify();
  });
});
