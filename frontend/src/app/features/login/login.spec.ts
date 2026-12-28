import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { beforeEach, afterEach, describe, expect, it, vi } from 'vitest';
import { LoginComponent } from './login';
import { AuthService } from '@shared/services';

describe('LoginComponent temporary password', () => {
  let http: HttpTestingController;
  let component: LoginComponent;
  const navigate = vi.fn();

  beforeEach(() => {
    localStorage.clear();
    navigate.mockClear();
    TestBed.configureTestingModule({
      imports: [LoginComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Router, useValue: { navigateByUrl: navigate } },
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({}) } } },
      ],
    });
    component = TestBed.createComponent(LoginComponent).componentInstance;
    http = TestBed.inject(HttpTestingController);
    http.expectOne(req => /\/assets\/i18n\/(da|en)\.json/.test(req.url)).flush({});
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  it('keeps the session unauthenticated until the new password is accepted', () => {
    component.username = 'synthetic-user';
    component.password = 'synthetic-code';
    component.onSubmit();
    http
      .expectOne('/api/auth/login')
      .flush({ code: 'temporaryPasswordChangeRequired' }, { status: 409, statusText: 'Conflict' });

    expect(component.changingTemporaryPassword()).toBe(true);
    expect(navigate).not.toHaveBeenCalled();
    expect(TestBed.inject(AuthService).isAuthenticated()).toBe(false);

    component.newPassword = 'synthetic-new-password';
    component.confirmPassword = 'not-a-match';
    component.onSubmit();
    http.expectNone('/api/auth/login');

    component.confirmPassword = component.newPassword;
    component.onSubmit();
    const request = http.expectOne('/api/auth/login');
    expect(request.request.body.newPassword).toBe('synthetic-new-password');
    request.flush({ token: 'test-token', user: { id: 1, username: component.username, roles: [], privileges: [] } });
    expect(TestBed.inject(AuthService).isAuthenticated()).toBe(true);
    expect(navigate).toHaveBeenCalledWith('/');
    expect(component.password).toBe('');
    expect(component.newPassword).toBe('');
  });
});
