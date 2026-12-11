import '@angular/compiler';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import da from '../../../../public/assets/i18n/da.json';
import en from '../../../../public/assets/i18n/en.json';
import { routes } from '../../app.routes';
import { SignupClosedComponent } from './signup-closed';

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
    http.verify();
  });

  it.each([
    { lang: 'en', dictionary: en, heading: 'Signup', closed: 'Registration through Fastasys is not open.' },
    { lang: 'da', dictionary: da, heading: 'Tilmelding', closed: 'Tilmelding via Fastasys er ikke åben.' },
  ])('shows a closed page in $lang without offering submission', async ({ lang, dictionary, heading, closed }) => {
    localStorage.setItem('fastasys_lang', lang);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/signup', SignupClosedComponent);
    http.expectOne(`/assets/i18n/${lang}.json`).flush(dictionary);
    harness.detectChanges();

    const page = harness.routeNativeElement;
    expect(page?.querySelector('h1')?.textContent?.trim()).toBe(heading);
    expect(page?.textContent).toContain(closed);
    expect(page?.querySelector('form, input, button[type="submit"]')).toBeNull();
    http.expectNone(request => request.url.startsWith('/api/signup'));
  });
});
