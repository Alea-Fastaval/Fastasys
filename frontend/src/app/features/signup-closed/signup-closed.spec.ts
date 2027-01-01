import '@angular/compiler';
import { Location } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import da from '../../../../public/assets/i18n/da.json';
import en from '../../../../public/assets/i18n/en.json';
import { routes } from '../../app.routes';
import { LoginComponent } from '../login/login';
import { SignupClosedComponent } from './signup-closed';
import { SignupPreviewComponent } from '../signup/signup-preview';

describe('Public signup while unavailable', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.removeItem('fastasys_lang');
    localStorage.removeItem('fastasys_auth_token');
    localStorage.removeItem('fastasys_auth_user');
    http.verify();
  });

  function expectNoSignupRequests(): void {
    http.expectNone(
      request => request.url.startsWith('/api/signup') || request.url.startsWith('/api/management/signup-form/preview'),
    );
  }

  it.each([
    { lang: 'en', dictionary: en, heading: 'Signup', closed: 'Registration through Fastasys is not open.' },
    { lang: 'da', dictionary: da, heading: 'Tilmelding', closed: 'Tilmelding via Fastasys er ikke åben.' },
  ])('shows a closed page in $lang without offering submission', async ({ lang, dictionary, heading, closed }) => {
    localStorage.setItem('fastasys_lang', lang);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/signup?preview=true', SignupClosedComponent);
    const status = await vi.waitFor(() => http.expectOne('/api/signup/status'));
    status.flush({ isSignupOpen: true, publicSignupReleased: false });
    await navigation;
    http.expectOne(`/assets/i18n/${lang}.json`).flush(dictionary);
    harness.detectChanges();

    const page = harness.routeNativeElement;
    expect(page?.querySelector('h1')?.textContent?.trim()).toBe(heading);
    expect(page?.textContent).toContain(closed);
    expect(page?.querySelector('form, input, button[type="submit"]')).toBeNull();
    expectNoSignupRequests();
  });

  it.each([{ isSignupOpen: false, publicSignupReleased: true }, { isSignupOpen: true }, null])(
    'fails closed outside the approved dates or when release status is absent (%s)',
    async status => {
      const harness = await RouterTestingHarness.create();
      const navigation = harness.navigateByUrl('/signup', SignupClosedComponent);
      const request = await vi.waitFor(() => http.expectOne('/api/signup/status'));
      if (status) request.flush(status);
      else request.flush(null, { status: 503, statusText: 'Unavailable' });
      await navigation;
      http.match('/assets/i18n/en.json').forEach(req => req.flush(en));
      harness.detectChanges();
      expect(harness.routeNativeElement?.querySelector('form')).toBeNull();
      expectNoSignupRequests();
    },
  );

  it('uses the existing participant component only after calendar and release are both open', async () => {
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/signup', SignupPreviewComponent);
    const status = await vi.waitFor(() => http.expectOne('/api/signup/status'));
    status.flush({ publicSignupReleased: true, isSignupOpen: true });
    await navigation;
    http.expectOne('/api/signup/pages').flush([]);
    http.expectOne('/api/signup/status').flush({ publicSignupReleased: true, isSignupOpen: true });
    http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
    http.expectOne('/api/signup/config/main').flush({});
    http.expectOne('/api/signup/config/hero').flush({});
    http.match('/assets/i18n/en.json').forEach(req => req.flush(en));
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('Fastaval signup');
    expect(http.match('/api/management/signup-form/preview')).toHaveLength(0);
  });

  it('removes a reset fragment even when recovery is unreleased', async () => {
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/signup/recovery#token=' + 'A'.repeat(64), SignupClosedComponent);
    const status = await vi.waitFor(() => http.expectOne('/api/signup/status'));
    status.flush({ publicSignupReleased: false, isSignupOpen: true });
    await navigation;
    http.match('/assets/i18n/en.json').forEach(req => req.flush(en));
    http.match('/assets/i18n/da.json').forEach(req => req.flush(da));
    harness.detectChanges();
    expect(TestBed.inject(Location).path(true)).toBe('/signup/recovery');
    expect(harness.routeNativeElement?.querySelector('form')).toBeNull();
    http.expectNone('/api/signup/code-recovery/redeem');
  });

  it('allows only existing-participant login and recovery after a released festival finishes', async () => {
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/signup', SignupPreviewComponent);
    const status = await vi.waitFor(() => http.expectOne('/api/signup/status'));
    const closed = { publicSignupReleased: true, isSignupOpen: false, isSignupFinished: true };
    status.flush(closed);
    await navigation;
    http.expectOne('/api/signup/pages').flush([]);
    http.expectOne('/api/signup/status').flush(closed);
    http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
    http.expectOne('/api/signup/config/main').flush({});
    http.expectOne('/api/signup/config/hero').flush({});
    http.match('/assets/i18n/en.json').forEach(req => req.flush(en));
    harness.detectChanges();
    expect(harness.routeNativeElement?.querySelector('#preview-code')).not.toBeNull();
    expect(harness.routeNativeElement?.querySelector('a[href="/signup/recovery"]')).not.toBeNull();
    expect(harness.routeNativeElement?.querySelector('.step-fields')).toBeNull();
    http.expectNone('/api/signup/submit');
  });

  it.each(['/management/signup-preview', '/internal/signup-preview'])(
    'does not expose %s to a signed-out visitor',
    async path => {
      const harness = await RouterTestingHarness.create();
      await harness.navigateByUrl(path, LoginComponent);
      http.match('/assets/i18n/en.json').forEach(request => request.flush(en));
      harness.detectChanges();
      expect(TestBed.inject(Router).url).toMatch(/^\/login(?:\?|$)/);
      expectNoSignupRequests();
    },
  );
});
