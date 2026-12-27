import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { SignupSettings } from '@shared/types';
import { SignupSettingsComponent, signupLocalInput, signupStatusKey } from './signup-settings';

const url = '/api/management/signup-settings';

const settings = (overrides: Partial<SignupSettings> = {}, status: Partial<SignupSettings['status']> = {}) =>
  ({
    signupStartLocal: null,
    datesRevision: 0,
    juniorSignupStartLocal: null,
    ...overrides,
    status: {
      isSignupOpen: false,
      isLateSignup: false,
      isJuniorSignupOpen: false,
      signupStart: '2027-02-01',
      signupEnd: '2027-02-28',
      juniorSignupStart: null,
      conventionStart: '2027-03-24',
      conventionEnd: '2027-03-29',
      payByDay: '2027-03-30',
      ...status,
    },
  }) satisfies SignupSettings;

describe('signupStatusKey', () => {
  it('reports the server calendar phase without using browser-local time', () => {
    expect(signupStatusKey(settings({}, { isSignupOpen: true }))).toBe('open');
    expect(signupStatusKey(settings({}, { isSignupOpen: true, isLateSignup: true }))).toBe('openLate');
    expect(signupStatusKey(settings())).toBe('closedNoStart');
    const scheduled = { signupStartLocal: '2026-12-01T00:00:00' };
    expect(signupStatusKey(settings(scheduled))).toBe('closedBeforeStart');
    expect(signupStatusKey(settings(scheduled, { signupEnd: null, conventionEnd: null }))).toBe('closedNoEnd');
    expect(signupStatusKey(settings(scheduled, { isSignupFinished: true }))).toBe('closedAfterEnd');
  });

  it('keeps entered Copenhagen hours and seconds without parsing through the device time zone', () => {
    expect(signupLocalInput('2026-12-01T00:00:00')).toBe('2026-12-01T00:00');
    expect(signupLocalInput('2026-12-01T00:00:34')).toBe('2026-12-01T00:00:34');
  });
});

describe('SignupSettingsComponent', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SignupSettingsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const render = (loaded: SignupSettings | null = settings()) => {
    const fixture = TestBed.createComponent(SignupSettingsComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    // The config editor below the calendar (SignupConfigComponent, tested on its own)
    http.expectOne('/api/management/signup-form/config').flush([]);
    if (loaded) {
      http.expectOne(url).flush(loaded);
      fixture.detectChanges();
    }
    return fixture;
  };

  const text = (element: HTMLElement, selector: string) => element.querySelector(selector)?.textContent?.trim();

  it('shows a second-precision Copenhagen opening picker, status and dates, without a switch', async () => {
    const fixture = render(
      settings({ signupStartLocal: '2026-12-01T00:00:34', juniorSignupStartLocal: '2027-01-15T10:00:00' }),
    );
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('input[type=checkbox]')).toBeNull();
    expect(text(element, '.signup-status')).toBe('signupSettings.status.closedBeforeStart');
    expect(text(element, '.junior-status')).toBe('signupSettings.status.juniorClosed');
    const value = (id: string) => element.querySelector<HTMLInputElement>(`#${id}`)?.value;
    const opening = element.querySelector<HTMLInputElement>('#signupStartLocal');
    expect(opening?.type).toBe('datetime-local');
    expect(opening?.step).toBe('1');
    expect(value('signupStartLocal')).toBe('2026-12-01T00:00:34');
    expect(value('signupEnd')).toBe('2027-02-28');
    expect(value('juniorSignupStartLocal')).toBe('2027-01-15T10:00');
    expect(value('conventionStart')).toBe('2027-03-24');
    expect(value('conventionEnd')).toBe('2027-03-29');
    expect(value('payByDay')).toBe('2027-03-30');
  });

  it('saves both local date-times with no browser conversion and never calls the old switch', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    expect(component.canSaveDates()).toBe(false);
    component.dates.signupStartLocal = '2027-02-03T14:50:30';
    component.dates.juniorSignupStartLocal = '2027-02-08T14:00';
    component.dates.payByDay = '';
    component.saveDates();

    const request = http.expectOne(url + '/dates');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({
      revision: 0,
      signupStartLocal: '2027-02-03T14:50:30',
      signupEnd: '2027-02-28',
      juniorSignupStartLocal: '2027-02-08T14:00',
      conventionStart: '2027-03-24',
      conventionEnd: '2027-03-29',
      payByDay: null,
    });
    http.expectNone(url);
    request.flush(
      settings(
        { datesRevision: 1, signupStartLocal: '2027-02-03T14:50:30', juniorSignupStartLocal: '2027-02-08T14:00:00' },
        { signupStart: '2027-02-03', payByDay: null },
      ),
    );
    expect(component.canSaveDates()).toBe(false);
    expect(component.datesUpdated()).toBe(true);
  });

  it('keeps unsaved dates and requires reload when the date revision is stale', () => {
    const component = render().componentInstance;
    component.dates.payByDay = '2027-03-31';
    component.saveDates();
    http.expectOne(url + '/dates').flush({ code: 'stale_dates' }, { status: 409, statusText: 'Conflict' });

    expect(component.error()).toBe('staleDates');
    expect(component.dates.payByDay).toBe('2027-03-31');
    expect(component.canSaveDates()).toBe(false);
  });

  it('keeps the unsaved date-time after a failed save', () => {
    const component = render().componentInstance;
    component.dates.signupStartLocal = '2027-02-25T18:35';
    component.saveDates();
    http.expectOne(url + '/dates').flush({}, { status: 500, statusText: 'Server error' });

    expect(component.dates.signupStartLocal).toBe('2027-02-25T18:35');
    expect(component.error()).toBe('updateFailed');
    expect(component.datesUpdated()).toBe(false);
    expect(component.canSaveDates()).toBe(true);
  });

  it('offers a retry when loading fails', () => {
    const fixture = render(null);
    http.expectOne(url).flush({}, { status: 500, statusText: 'Server error' });
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('form')).toBeNull();

    element.querySelector('button')?.click();
    http.expectOne(url).flush(settings());
    fixture.detectChanges();
    expect(fixture.componentInstance.loaded()).toBe(true);
  });

  it('shows an access error for forbidden reads', () => {
    const fixture = render(null);
    http.expectOne(url).flush({}, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.textContent).toContain('signupSettings.forbidden');
    expect(element.querySelector('form')).toBeNull();
    expect(element.querySelector('button')).toBeNull();
    expect(fixture.componentInstance.canSaveDates()).toBe(false);
  });
});
