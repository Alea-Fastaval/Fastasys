import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuthService } from '@shared/services';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { routes } from '../../app.routes';

@Component({ template: '<h1>Test destination</h1>' })
class Destination {
  public confirmNavigation(): boolean {
    return true;
  }
}

describe('account administration routes', () => {
  afterEach(() => localStorage.clear());

  it('only makes the two tabs and legacy rights bookmark routable for admins', async () => {
    const management = routes.find(route => route.path === 'user-management');
    if (!management?.children) throw Error('Account management routes are missing');
    const exp = Math.floor(Date.now() / 1000) + 60;
    const user = {
      id: 1,
      username: 'test',
      firstName: 'Test',
      lastName: '',
      email: '',
      roles: [],
      privileges: ['role_edit'],
    };
    localStorage.setItem('fastasys_auth_token', `header.${btoa(JSON.stringify({ exp }))}.signature`);
    localStorage.setItem('fastasys_auth_user', JSON.stringify(user));
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', pathMatch: 'full', component: Destination },
          {
            ...management,
            children: management.children.map(route =>
              route.component ? { ...route, component: Destination } : route,
            ),
          },
        ]),
      ],
    });
    const harness = await RouterTestingHarness.create();
    const router = TestBed.inject(Router);
    const auth = TestBed.inject(AuthService);
    const http = TestBed.inject(HttpTestingController);
    async function resolveSession(): Promise<void> {
      (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({ userId: '1', privileges: user.privileges });
    }
    for (const path of ['users', 'roles', 'rights']) {
      const denied = harness.navigateByUrl('/user-management/' + path);
      await resolveSession();
      await denied;
      expect(router.url).toBe('/');
    }

    auth.currentUser.set({ ...user, roles: ['Admin'] });
    const navigation = harness.navigateByUrl('/user-management/rights');
    await resolveSession();
    await navigation;
    expect(router.url).toBe('/user-management/roles');
    http.expectOne('/assets/i18n/en.json').flush({ nav: { users: 'Users', roles: 'Roles' } });
    harness.detectChanges();

    const account = harness.routeNativeElement;
    if (!account) throw Error('Account management is missing');
    expect(account.querySelectorAll('nav a')).toHaveLength(2);
    expect(account.querySelector('a[aria-current="page"]')?.getAttribute('href')).toBe('/user-management/roles');
    const users = '/user-management/users';
    const usersTab = account.querySelector<HTMLAnchorElement>(`a[href="${users}"]`);
    if (!usersTab) throw Error('Users tab is missing');
    usersTab.click();
    await resolveSession();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(router.url).toBe(users);
    expect(account.querySelector('a[aria-current="page"]')?.getAttribute('href')).toBe(users);

    const deepLink = harness.navigateByUrl(users + '?roleId=1');
    await deepLink;
    expect(router.url).toBe(users + '?roleId=1');
    expect(account.querySelector('a[aria-current="page"]')?.getAttribute('href')).toBe(users);
    http.verify();
  });
});
