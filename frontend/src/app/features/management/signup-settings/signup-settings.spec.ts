import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { SignupSettings } from '@shared/types';
import { SignupSettingsComponent, signupStatusKey } from './signup-settings';

const url = '/api/management/signup-settings';

const settings = (overrides: Partial<SignupSettings> = {}, status: Partial<SignupSettings['status']> = {}) =>
  ({
    isOpen: false,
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
  it('says why the signup is open or closed', () => {
    expect(signupStatusKey(settings({ isOpen: true }, { isSignupOpen: true }))).toBe('open');
    expect(signupStatusKey(settings({ isOpen: true }, { isSignupOpen: true, isLateSignup: true }))).toBe('openLate');
    expect(signupStatusKey(settings({ isOpen: false }))).toBe('closedSwitchedOff');
    // Switched on but closed: the opening day hasn't begun, or it isn't set
    expect(signupStatusKey(settings({ isOpen: true }))).toBe('closedBeforeStart');
    expect(signupStatusKey(settings({ isOpen: true }, { signupStart: null }))).toBe('closedNoStart');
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
    // The config editor below the switch (SignupConfigComponent, tested on its own)
    http.expectOne('/api/management/signup-form/config').flush([]);
    if (loaded) {
      http.expectOne(url).flush(loaded);
      fixture.detectChanges();
    }
    return fixture;
  };

  const text = (element: HTMLElement, selector: string) => element.querySelector(selector)?.textContent?.trim();

  it('shows the switch, the status and the dates', async () => {
    const fixture = render(settings({ juniorSignupStartLocal: '2027-01-15T10:00:00' }));
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    expect(fixture.componentInstance.isOpen).toBe(false);
    expect(text(element, '.signup-status')).toBe('signupSettings.status.closedSwitchedOff');
    expect(text(element, '.junior-status')).toBe('signupSettings.status.juniorClosed');
    const value = (id: string) => element.querySelector<HTMLInputElement>(`#${id}`)?.value;
    expect(value('signupEnd')).toBe('2027-02-28');
    expect(value('juniorSignupStartLocal')).toBe('2027-01-15T10:00');
    expect(value('conventionStart')).toBe('2027-03-24');
    expect(value('conventionEnd')).toBe('2027-03-29');
    expect(value('payByDay')).toBe('2027-03-30');
  });

  it('saves date values separately without changing a pending switch choice', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    expect(component.canSaveDates()).toBe(false);
    component.dates.signupStart = '2027-02-03';
    component.dates.juniorSignupStartLocal = '2027-02-08T14:00';
    component.dates.payByDay = '';
    component.isOpen = true;
    component.saveDates();

    const request = http.expectOne(url + '/dates');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({
      revision: 0,
      signupStart: '2027-02-03',
      signupEnd: '2027-02-28',
      juniorSignupStartLocal: '2027-02-08T14:00',
      conventionStart: '2027-03-24',
      conventionEnd: '2027-03-29',
      payByDay: null,
    });
    http.expectNone(url);
    request.flush(
      settings(
        { datesRevision: 1, juniorSignupStartLocal: '2027-02-08T14:00:00' },
        { signupStart: '2027-02-03', payByDay: null },
      ),
    );
    expect(component.isOpen).toBe(true);
    expect(component.settings()?.isOpen).toBe(false);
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

  it('sends only a change of the switch, and shows the new status', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    expect(component.canSubmit()).toBe(false);

    component.isOpen = true;
    expect(component.canSubmit()).toBe(true);
    component.submit();
    const request = http.expectOne(url);
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ isOpen: true });
    expect(component.canSubmit()).toBe(false);

    request.flush(settings({ isOpen: true }, { isSignupOpen: true }));
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    expect(component.updated()).toBe(true);
    expect(element.textContent).toContain('signupSettings.updated');
    expect(text(element, '.signup-status')).toBe('signupSettings.status.open');
    expect(component.canSubmit()).toBe(false);
  });

  it('keeps the choice after a failed update so it can be retried', () => {
    const component = render().componentInstance;
    component.isOpen = true;
    component.submit();
    http.expectOne(url).flush({}, { status: 500, statusText: 'Server error' });

    expect(component.isOpen).toBe(true);
    expect(component.error()).toBe('updateFailed');
    expect(component.updated()).toBe(false);
    expect(component.canSubmit()).toBe(true);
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

  it('shows an access error without the switch for forbidden reads', () => {
    const fixture = render(null);
    http.expectOne(url).flush({}, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.textContent).toContain('signupSettings.forbidden');
    expect(element.querySelector('form')).toBeNull();
    expect(element.querySelector('button')).toBeNull();
    expect(fixture.componentInstance.canSubmit()).toBe(false);
  });
});
