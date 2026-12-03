import '@angular/compiler';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '@shared/services';
import { expect, it } from 'vitest';
import { ProfileComponent } from './profile';

it('loads and saves profile fields and updates the signed-in user', async () => {
  await TestBed.configureTestingModule({
    imports: [ProfileComponent],
    providers: [provideHttpClient(), provideHttpClientTesting()],
  }).compileComponents();

  const auth = TestBed.inject(AuthService);
  const http = TestBed.inject(HttpTestingController);
  const original = { firstName: 'Admin', lastName: 'User', email: 'admin@example.com' };
  const user = { ...original, id: 1, username: 'admin', roles: ['Admin'], privileges: [] };
  auth.currentUser.set(user);

  const fixture = TestBed.createComponent(ProfileComponent);
  fixture.detectChanges();
  http.expectOne('/assets/i18n/en.json').flush({});
  http.expectOne({ method: 'GET', url: '/api/profile' }).flush(original);
  expect(fixture.componentInstance.profile()).toEqual(original);

  const updated = { ...original, firstName: 'Ada', email: 'ada@example.com' };
  fixture.componentInstance.save(updated);
  const request = http.expectOne({ method: 'PUT', url: '/api/profile' });
  expect(request.request.body).toEqual(updated);
  request.flush(updated);

  expect(fixture.componentInstance.saved()).toBe(true);
  expect(auth.currentUser()).toEqual({ ...user, ...updated });
  expect(localStorage.getItem('fastasys_auth_user')).toBe(JSON.stringify({ ...user, ...updated }));
  http.verify();
});
