import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse, HttpRequest, HttpHandlerFn, HttpResponse } from '@angular/common/http';
import { Router } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { tokenInterceptor } from './token.interceptor';
import { AuthService } from '@shared/services';
import { ACCESS_PREVIEW_HEADER, clearAccessPreview, storeAccessPreview } from '../services/preview-storage';
import { describe, beforeEach, afterEach, it, expect, vi } from 'vitest';

describe('tokenInterceptor', () => {
  let token: string | null;
  const navigate = vi.fn();
  const logout = vi.fn(() => {
    token = null;
  });

  beforeEach(() => {
    token = null;
    navigate.mockClear();
    logout.mockClear();
    TestBed.configureTestingModule({
      providers: [
        { provide: AuthService, useValue: { getToken: () => token, isAuthenticated: () => !!token, logout } },
        { provide: Router, useValue: { navigate } },
      ],
    });
  });

  afterEach(() => clearAccessPreview());

  it('carries the scoped preview grant across ordinary API and public signup requests without replacing the admin token', () => {
    token = 'original-admin-jwt';
    storeAccessPreview({
      actorId: 5,
      ticket: 'preview-ticket',
      expiresAt: '2027-03-24T11:00:00Z',
      user: { id: 8, username: 'test', email: '', firstName: '', lastName: '', roles: [], privileges: [] },
    });

    for (const url of ['/api/participants', '/api/signup/status']) {
      const request = new HttpRequest('GET', url);
      TestBed.runInInjectionContext(() =>
        tokenInterceptor(request, modified => {
          expect(modified.headers.get('Authorization')).toBe('Bearer original-admin-jwt');
          expect(modified.headers.get(ACCESS_PREVIEW_HEADER)).toBe('preview-ticket');
          return of(new HttpResponse<unknown>());
        }),
      );
    }
    const asset = new HttpRequest('GET', '/assets/i18n/da.json');
    TestBed.runInInjectionContext(() =>
      tokenInterceptor(asset, modified => {
        expect(modified.headers.has('Authorization')).toBe(false);
        expect(modified.headers.has(ACCESS_PREVIEW_HEADER)).toBe(false);
        return of(new HttpResponse<unknown>());
      }),
    );
  });

  it('keeps the public payment capability separate from staff authentication and previews', () => {
    token = 'original-admin-jwt';
    storeAccessPreview({
      actorId: 5,
      ticket: 'preview-ticket',
      expiresAt: '2027-03-24T11:00:00Z',
      user: { id: 8, username: 'test', email: '', firstName: '', lastName: '', roles: [], privileges: [] },
    });
    for (const url of ['/api/public/payments/preview', '/api/public/payments/start']) {
      const request = new HttpRequest('POST', url, { token: 'fictional-link' });
      TestBed.runInInjectionContext(() =>
        tokenInterceptor(request, modified => {
          expect(modified.headers.has('Authorization')).toBe(false);
          expect(modified.headers.has(ACCESS_PREVIEW_HEADER)).toBe(false);
          expect(modified.body).toEqual({ token: 'fictional-link' });
          return of(new HttpResponse<unknown>());
        }),
      );
    }
  });

  it('should attach Authorization Bearer header when token exists', () => {
    token = 'test-jwt-token';
    const req = new HttpRequest('GET', '/api/participants');
    const next: HttpHandlerFn = modifiedReq => {
      expect(modifiedReq.headers.get('Authorization')).toBe('Bearer test-jwt-token');
      return of(new HttpResponse<unknown>({ status: 200 }));
    };

    TestBed.runInInjectionContext(() => tokenInterceptor(req, next));
  });

  it('should pass original request when token is null', () => {
    const req = new HttpRequest('GET', '/api/participants');
    const next: HttpHandlerFn = modifiedReq => {
      expect(modifiedReq.headers.has('Authorization')).toBe(false);
      return of(new HttpResponse<unknown>({ status: 200 }));
    };

    TestBed.runInInjectionContext(() => tokenInterceptor(req, next));
  });

  it.each([401, 403, 500])('only signs out when an API request returns 401 (received %s)', status => {
    token = 'test-jwt-token';
    const request = new HttpRequest('GET', '/api/participants');
    const failure = new HttpErrorResponse({ status });
    const onError = vi.fn();

    TestBed.runInInjectionContext(() => tokenInterceptor(request, () => throwError(() => failure))).subscribe({
      error: onError,
    });

    expect(onError).toHaveBeenCalledWith(failure);
    if (status === 401) {
      expect(logout).toHaveBeenCalledOnce();
      expect(navigate).toHaveBeenCalledWith(['/login'], { replaceUrl: true });
    } else {
      expect(logout).not.toHaveBeenCalled();
      expect(navigate).not.toHaveBeenCalled();
    }
  });

  it('lets the login page handle a failed sign-in', () => {
    token = 'test-jwt-token';
    const request = new HttpRequest('POST', '/api/auth/login', {});
    const failure = new HttpErrorResponse({ status: 401 });
    const onError = vi.fn();
    const next: HttpHandlerFn = unmodifiedRequest => {
      expect(unmodifiedRequest.headers.has('Authorization')).toBe(false);
      return throwError(() => failure);
    };

    TestBed.runInInjectionContext(() => tokenInterceptor(request, next)).subscribe({ error: onError });

    expect(onError).toHaveBeenCalledWith(failure);
    expect(logout).not.toHaveBeenCalled();
    expect(navigate).not.toHaveBeenCalled();
  });

  it('ignores a late 401 after another user signs in', () => {
    token = 'old-token';
    const request = new HttpRequest('GET', '/api/participants');
    const response = new Subject<never>();
    TestBed.runInInjectionContext(() => tokenInterceptor(request, () => response)).subscribe({ error: vi.fn() });

    token = 'new-token';
    response.error(new HttpErrorResponse({ status: 401 }));

    expect(logout).not.toHaveBeenCalled();
    expect(navigate).not.toHaveBeenCalled();
  });
});
