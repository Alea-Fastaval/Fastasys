import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { SignupResetComponent } from './signup-reset';

const url = '/api/management/signup-reset';

describe('SignupResetComponent', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SignupResetComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const render = () => {
    const fixture = TestBed.createComponent(SignupResetComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    return fixture;
  };

  const flash = (element: HTMLElement) => element.querySelector('app-notification');

  it("shows the previous system's question and checkbox, unchecked", () => {
    const fixture = render();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('.question')?.textContent?.trim()).toBe('signupReset.question');
    const checkbox = element.querySelector<HTMLInputElement>('input[type=checkbox]');
    expect(checkbox?.labels?.[0]?.textContent?.trim()).toBe('signupReset.confirm');
    expect(checkbox?.checked).toBe(false);
    expect(fixture.componentInstance.confirmed).toBe(false);
    expect(flash(element)).toBeNull();
  });

  it('sends the confirmation and says the signups are deleted', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    component.confirmed = true;

    component.submit();
    const request = http.expectOne(url);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ confirm: true });
    expect(component.busy()).toBe(true);
    request.flush({ deletedParticipants: 2, deletedSubmissions: 3 });
    fixture.detectChanges();

    expect(
      document.querySelector('.fastasys-notification .ant-notification-notice-message')?.textContent?.trim(),
    ).toContain('signupReset.reset');
    expect(document.querySelector('.fastasys-notification [role=status]')).not.toBeNull();
    // The checkbox is cleared, so a second reset needs a new confirmation
    expect(component.confirmed).toBe(false);
    expect(component.busy()).toBe(false);
  });

  // As in the previous system the button works without the checkbox; the API refuses, and nothing is deleted
  it('says nothing was deleted when the checkbox is not checked', () => {
    const fixture = render();
    const component = fixture.componentInstance;

    component.submit();
    const request = http.expectOne(url);
    expect(request.request.body).toEqual({ confirm: false });
    request.flush({ error: 'not_confirmed' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(
      document.querySelector('.fastasys-notification .ant-notification-notice-message')?.textContent?.trim(),
    ).toContain('signupReset.notConfirmed');
    expect(document.querySelector('.fastasys-notification [role=alert]')).not.toBeNull();
  });

  it('tells a failure and a missing access apart', () => {
    const component = render().componentInstance;
    component.confirmed = true;

    component.submit();
    http.expectOne(url).flush({}, { status: 500, statusText: 'Server error' });
    expect(component.message()).toBe('resetFailed');
    expect(component.confirmed).toBe(true);

    component.submit();
    http.expectOne(url).flush({}, { status: 403, statusText: 'Forbidden' });
    expect(component.message()).toBe('forbidden');
  });
});
