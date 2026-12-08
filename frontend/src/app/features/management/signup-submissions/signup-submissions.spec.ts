import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { UnconfirmedSignupSubmission } from '@shared/types';
import { SignupSubmissionsComponent } from './signup-submissions';

const url = '/api/management/signup-submissions';

const submissions: UnconfirmedSignupSubmission[] = [
  {
    id: 2,
    createdAt: '2027-02-03T09:00:00Z',
    language: 'en',
    participantId: 7,
    name: 'Bobo',
    email: 'bo@example.com',
  },
  { id: 1, createdAt: '2027-02-01T09:00:00Z', language: 'da', participantId: null, name: '', email: '' },
];

describe('SignupSubmissionsComponent', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SignupSubmissionsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  const render = (loaded: UnconfirmedSignupSubmission[] | null = submissions) => {
    const fixture = TestBed.createComponent(SignupSubmissionsComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    if (loaded) {
      http.expectOne(url).flush(loaded);
      fixture.detectChanges();
    }
    return fixture;
  };

  const rows = (element: HTMLElement) =>
    Array.from(element.querySelectorAll('tbody tr')).map(row =>
      Array.from(row.querySelectorAll('td'))
        .slice(0, 5)
        .map(cell => cell.textContent?.trim()),
    );

  it('lists the unconfirmed signups in Danish time, with the participant an edit belongs to', () => {
    const element = render().nativeElement as HTMLElement;

    expect(rows(element)).toEqual([
      ['2027-02-03 10:00', 'Bobo', 'bo@example.com', 'signupSubmissions.languages.en', '7'],
      ['2027-02-01 10:00', '–', '–', 'signupSubmissions.languages.da', 'signupSubmissions.newParticipant'],
    ]);
    expect(element.querySelector('td.participant a')?.getAttribute('href')).toBe('/participants/7');
    expect(element.querySelector('app-button.delete-all')).not.toBeNull();
  });

  it('says so when there are none, without the delete-all button', () => {
    const element = render([]).nativeElement as HTMLElement;

    expect(element.querySelector('.empty')?.textContent?.trim()).toBe('signupSubmissions.empty');
    expect(element.querySelector('table')).toBeNull();
    expect(element.querySelector('app-button.delete-all')).toBeNull();
  });

  it('deletes one signup after a confirm', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);

    component.delete(submissions[1]);
    expect(confirm).toHaveBeenCalledWith('signupSubmissions.confirmDelete');
    http.expectNone(`${url}/1`);

    confirm.mockReturnValue(true);
    component.delete(submissions[1]);
    const request = http.expectOne(`${url}/1`);
    expect(request.request.method).toBe('DELETE');
    request.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();

    expect(component.submissions()?.map(s => s.id)).toEqual([2]);
    expect(component.message()).toBe('deleted');
  });

  it('reloads the list when the signup is already gone', () => {
    const component = render().componentInstance;
    vi.spyOn(window, 'confirm').mockReturnValue(true);

    component.delete(submissions[1]);
    http.expectOne(`${url}/1`).flush({}, { status: 404, statusText: 'Not Found' });
    http.expectOne(url).flush([submissions[0]]);

    expect(component.submissions()?.map(s => s.id)).toEqual([2]);
    expect(component.error()).toBe('notFound');
  });

  it('keeps the list when a delete fails', () => {
    const component = render().componentInstance;
    vi.spyOn(window, 'confirm').mockReturnValue(true);

    component.delete(submissions[1]);
    http.expectOne(`${url}/1`).flush({}, { status: 500, statusText: 'Server error' });

    expect(component.submissions()?.map(s => s.id)).toEqual([2, 1]);
    expect(component.error()).toBe('deleteFailed');
    expect(component.busy()).toBe(false);
  });

  it('deletes all unconfirmed signups after a confirm, and tells how many', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);

    component.deleteAll();
    expect(confirm).toHaveBeenCalledWith('signupSubmissions.confirmDeleteAll');
    http.expectNone(url);

    confirm.mockReturnValue(true);
    component.deleteAll();
    const request = http.expectOne(url);
    expect(request.request.method).toBe('DELETE');
    request.flush({ deleted: 2 });
    fixture.detectChanges();

    expect(component.submissions()).toEqual([]);
    expect(component.message()).toBe('allDeleted');
    expect(component.deletedCount()).toBe(2);
    expect((fixture.nativeElement as HTMLElement).querySelector('.empty')).not.toBeNull();
  });

  it('offers a retry when loading fails, and none when access is denied', () => {
    let fixture = render(null);
    http.expectOne(url).flush({}, { status: 500, statusText: 'Server error' });
    fixture.detectChanges();
    let element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('signupSubmissions.loadFailed');

    element.querySelector<HTMLButtonElement>('app-button.retry button')?.click();
    http.expectOne(url).flush(submissions);
    fixture.detectChanges();
    expect(rows(element)).toHaveLength(2);

    fixture = render(null);
    http.expectOne(url).flush({}, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('signupSubmissions.forbidden');
    expect(element.querySelector('app-button.retry')).toBeNull();
    expect(element.querySelector('table')).toBeNull();
  });
});
