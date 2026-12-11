import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuthService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { adminManagementGuard } from './admin-management.guard';

@Component({ template: '<h1>{{ heading }}</h1>' })
class Destination {
  protected readonly heading = 'Test destination';
}

describe('account administration routes', () => {
  it('only makes the management screens routable for admins', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideRouter([
          { path: '', component: Destination },
          { path: 'user-management/roles', component: Destination, canActivate: [adminManagementGuard] },
          { path: 'user-management/rights', component: Destination, canActivate: [adminManagementGuard] },
        ]),
      ],
    });
    const harness = await RouterTestingHarness.create();
    const router = TestBed.inject(Router);
    const auth = TestBed.inject(AuthService);
    const user = {
      id: 1,
      username: 'test',
      firstName: 'Test',
      lastName: '',
      email: '',
      roles: [],
      privileges: ['role_edit'],
    };
    auth.currentUser.set(user);
    await harness.navigateByUrl('/user-management/rights');
    expect(router.url).toBe('/');
    auth.currentUser.set({ ...user, roles: ['Admin'] });
    await harness.navigateByUrl('/user-management/roles');
    expect(router.url).toBe('/user-management/roles');
    await harness.navigateByUrl('/user-management/rights');
    expect(router.url).toBe('/user-management/rights');
  });
});
