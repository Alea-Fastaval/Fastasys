import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { NgModel } from '@angular/forms';
import { TranslationService } from '@shared/services';
import { assert, describe, expect, it } from 'vitest';
import { HeroCoordinationComponent } from './hero-coordination';

const base = '/api/hero-force/coordination';
const shifts = [
  { id: 1, title: 'Coffee', maxParticipants: 1, availabilityCategoryId: 7, categoryName: 'Kaffe' },
  { id: 2, title: 'Tea', maxParticipants: 2, availabilityCategoryId: null, categoryName: 'Legacy' },
].map(row => ({ ...row, startTime: '2027-03-25T10:00:00Z', endTime: '2027-03-25T12:00:00Z' }));

const request = {
  id: 8,
  organizerAreaId: 2,
  title: 'Decorate',
  description: 'Prepare Ottofest',
  meetingPlace: 'Hall A',
  start: '2027-03-28T13:00:00Z',
  end: '2027-03-28T16:00:00Z',
  arrival: '2027-03-28T12:45:00Z',
  requestedParticipants: 5,
  revision: 1,
};

function fixture(empty = false, withRequest = false) {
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
    requests: withRequest ? [request] : [],
    areas: withRequest ? [{ id: 2, nameDanish: 'Ottofest', nameEnglish: 'Ottofest', isArchived: false }] : [],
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
    http.expectOne({ method: 'GET', url: base + '/shifts/2/candidates' }).flush([{ participantId: 3, name: 'Taylor' }]);
    component.detectChanges();
    await component.whenStable();
    const search = page.querySelector<HTMLInputElement>('input[name=candidateSearch]');
    assert(search);
    search.value = 'Taylor';
    search.dispatchEvent(new Event('input'));
    const candidate = component.debugElement.query(By.css('app-select[name=volunteer]')).injector.get(NgModel);
    candidate.viewToModelUpdate(3);
    search.form?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    const request = http.expectOne({ method: 'PUT', url: base + '/shifts/2/assignments' });
    expect(request.request.body).toEqual({ participantId: 3 });
    request.flush({ code: 'overlap' }, { status: 409, statusText: 'Conflict' });
    component.detectChanges();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('heroCoordination.overlap');
    http.verify();
  });
  it('edits an existing roster shift using the original snapshot and keeps the draft on conflict', async () => {
    const { component, http, page } = fixture();
    page.querySelector<HTMLButtonElement>('button[aria-label="heroCoordination.editShift: Coffee"]')?.click();
    component.detectChanges();
    await component.whenStable();
    const title = page.querySelector<HTMLInputElement>('input[name=title]');
    assert(title);
    expect(title.value).toBe('Coffee');
    title.value = 'Updated';
    title.dispatchEvent(new Event('input'));
    title.form?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    const request = http.expectOne({ method: 'PUT', url: base + '/shifts/1' });
    expect(request.request.body).toEqual({
      expected: { categoryId: 7, title: 'Coffee', start: shifts[0].startTime, end: shifts[0].endTime, capacity: 1 },
      shift: { categoryId: 7, title: 'Updated', start: shifts[0].startTime, end: shifts[0].endTime, capacity: 1 },
    });
    request.flush({ code: 'retry' }, { status: 409, statusText: 'Conflict' });
    component.detectChanges();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('heroCoordination.retry');
    expect(title.value).toBe('Updated');
    expect(page.textContent).toContain('1 / 1');
    const cancel = Array.from(page.querySelectorAll<HTMLButtonElement>('button')).find(
      button => button.textContent?.trim() === 'heroCoordination.cancelEdit',
    );
    assert(cancel);
    cancel.click();
    component.detectChanges();
    await component.whenStable();
    expect(title.value).toBe('');

    page.querySelector<HTMLButtonElement>('button[aria-label="heroCoordination.editShift: Tea"]')?.click();
    component.detectChanges();
    await component.whenStable();
    expect(title.value).toBe('Tea');
    title.value = 'Updated legacy';
    title.dispatchEvent(new Event('input'));
    title.form?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    const legacy = http.expectOne({ method: 'PUT', url: base + '/shifts/2' });
    expect(legacy.request.body).toEqual({
      expected: { categoryId: null, title: 'Tea', start: shifts[1].startTime, end: shifts[1].endTime, capacity: 2 },
      shift: {
        categoryId: null,
        title: 'Updated legacy',
        start: shifts[1].startTime,
        end: shifts[1].endTime,
        capacity: 2,
      },
    });
    legacy.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne({ method: 'GET', url: base }).flush({
      categories: [{ id: 7, nameDanish: 'Kaffe', nameEnglish: 'Cafe' }],
      shifts: [shifts[0], { ...shifts[1], title: 'Updated legacy' }],
      availability: [],
      assignments: [{ shiftId: 1, participantId: 4, name: 'Bill' }],
    });
    component.detectChanges();
    expect(page.textContent).toContain('Updated legacy');
    expect(page.textContent).toContain('1 / 1');
    http.verify();
  });
  it('plans fewer helpers than requested without changing the staffing request', async () => {
    const { component, http, page } = fixture(false, true);
    const panel = page.querySelector('app-staffing-requests');
    assert(panel);
    expect(panel.textContent).toContain('Decorate');
    expect(panel.textContent).toContain('heroCoordination.unplanned');
    expect(panel.textContent).toContain('2027-03-28 14:45');
    const plan = Array.from(panel.querySelectorAll<HTMLButtonElement>('button')).find(
      button => button.textContent?.trim() === 'heroCoordination.planRequest',
    );
    assert(plan);
    plan.click();
    component.detectChanges();
    await component.whenStable();
    const category = component.debugElement.query(By.css('app-select[name=planCategory]')).injector.get(NgModel);
    category.viewToModelUpdate(7);
    const capacity = panel.querySelector<HTMLInputElement>('input[name=planCapacity]');
    assert(capacity);
    expect(capacity.value).toBe('5');
    capacity.value = '4';
    capacity.dispatchEvent(new Event('input'));
    capacity.form?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    const saved = http.expectOne({ method: 'POST', url: base + '/requests/8/shifts' });
    expect(saved.request.body).toEqual({ categoryId: 7, capacity: 4, revision: 1 });
    saved.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne({ method: 'GET', url: base }).flush({
      categories: [{ id: 7, nameDanish: 'Kaffe', nameEnglish: 'Cafe' }],
      requests: [request],
      areas: [{ id: 2, nameDanish: 'Ottofest', nameEnglish: 'Ottofest', isArchived: false }],
      shifts: [{ ...shifts[0], staffingRequestId: 8, maxParticipants: 4, usesTaskStart: true }],
      availability: [],
      assignments: [{ shiftId: 1, participantId: 4, name: 'Bill' }],
    });
    component.detectChanges();
    const cells = Array.from(panel.querySelectorAll('tbody tr td')).map(cell => cell.textContent?.trim());
    expect(cells.slice(2, 6)).toEqual(['5', '4', '1', '3']);
    http.verify();
  });
});
