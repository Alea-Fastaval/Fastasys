import '@angular/compiler';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { tokenInterceptor } from '@shared/interceptors';
import { AuthService } from '@shared/services';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { authGuard } from './auth.guard';

@Component({ template: '{{ title }}' })
class ProtectedPage {
  readonly title = 'Rooms';
}

@Component({ template: '{{ title }}' })
class LoginPage {
  readonly title = 'Login';
}

describe('authGuard', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'resources/rooms', component: ProtectedPage, canActivate: [authGuard] },
          { path: 'login', component: LoginPage },
        ]),
        provideHttpClient(withInterceptors([tokenInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function storeToken(exp: number): string {
    const token = `header.${btoa(JSON.stringify({ exp }))}.signature`;
    localStorage.setItem('fastasys_auth_token', token);
    return token;
  }

  it.each([null, 'invalid-token', 'expired'])('redirects with a missing or invalid token (%s)', async stored => {
    if (stored === 'expired') {
      storeToken(Math.floor(Date.now() / 1000) - 60);
    } else if (stored) {
      localStorage.setItem('fastasys_auth_token', stored);
    }

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/resources/rooms', LoginPage);

    http.expectNone('/api/auth/me');
    expect(localStorage.getItem('fastasys_auth_token')).toBeNull();
  });

  it('lets the user in once the API accepts the stored token', async () => {
    const token = storeToken(Math.floor(Date.now() / 1000) + 60);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/resources/rooms', ProtectedPage);

    const request = await vi.waitFor(() => http.expectOne('/api/auth/me'));
    expect(request.request.headers.get('Authorization')).toBe(`Bearer ${token}`);
    request.flush({ userId: '1' });

    await navigation;
    expect(TestBed.inject(Router).url).toBe('/resources/rooms');
  });

  it('clears the session and redirects when the API rejects a stored token', async () => {
    storeToken(Math.floor(Date.now() / 1000) + 60);
    localStorage.setItem('fastasys_auth_user', '{}');
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/resources/rooms', LoginPage);

    const request = await vi.waitFor(() => http.expectOne('/api/auth/me'));
    request.flush(null, { status: 401, statusText: 'Unauthorized' });

    await navigation;
    expect(TestBed.inject(Router).url).toBe('/login?returnUrl=%2Fresources%2Frooms');
    expect(TestBed.inject(AuthService).isAuthenticated()).toBe(false);
    expect(localStorage.getItem('fastasys_auth_token')).toBeNull();
    expect(localStorage.getItem('fastasys_auth_user')).toBeNull();
  });

  it('keeps an unexpired session during a temporary API outage', async () => {
    const token = storeToken(Math.floor(Date.now() / 1000) + 60);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/resources/rooms', ProtectedPage);

    const request = await vi.waitFor(() => http.expectOne('/api/auth/me'));
    request.flush(null, { status: 503, statusText: 'Service Unavailable' });

    await navigation;
    expect(TestBed.inject(AuthService).getToken()).toBe(token);
  });
});
