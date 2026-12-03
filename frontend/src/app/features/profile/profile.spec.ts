import '@angular/compiler';
import { TestbedHarnessEnvironment } from '@angular/cdk/testing/testbed';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatButtonHarness } from '@angular/material/button/testing';
import { MatDialogHarness } from '@angular/material/dialog/testing';
import { MatInputHarness } from '@angular/material/input/testing';
import { AuthService } from '@shared/services';
import { beforeEach, expect, it, vi } from 'vitest';
import { ProfileComponent } from './profile';

beforeEach(async () => {
  await TestBed.configureTestingModule({
    imports: [ProfileComponent],
    providers: [provideHttpClient(), provideHttpClientTesting()],
  }).compileComponents();
});

it('loads and saves profile fields and updates the signed-in user', () => {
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

it('changes the password only through the dialog and keeps it open on an incorrect password', async () => {
  const http = TestBed.inject(HttpTestingController);
  const fixture = TestBed.createComponent(ProfileComponent);
  fixture.detectChanges();
  http.expectOne('/assets/i18n/en.json').flush({});
  http.expectOne('/api/profile').flush({ firstName: 'Ada', lastName: 'Lovelace', email: 'ada@example.com' });

  const loader = TestbedHarnessEnvironment.loader(fixture);
  const documentLoader = TestbedHarnessEnvironment.documentRootLoader(fixture);
  expect(await loader.hasHarness(MatInputHarness.with({ selector: '[type="password"]' }))).toBe(false);
  const changePassword = await loader.getHarness(
    MatButtonHarness.with({ text: 'profile.changePassword', selector: '.page-header button' }),
  );
  await changePassword.click();
  const dialog = await documentLoader.getHarness(MatDialogHarness);
  const submit = await documentLoader.getHarness(
    MatButtonHarness.with({ text: 'profile.changePassword', selector: '[type="submit"]' }),
  );
  expect(await submit.isDisabled()).toBe(true);

  const current = await documentLoader.getHarness(MatInputHarness.with({ selector: '[name="currentPassword"]' }));
  const replacement = await documentLoader.getHarness(MatInputHarness.with({ selector: '[name="newPassword"]' }));
  await current.setValue('incorrect');
  await replacement.setValue('new-password');
  await submit.click();

  const failed = http.expectOne({ method: 'PUT', url: '/api/profile/password' });
  expect(failed.request.body).toEqual({ currentPassword: 'incorrect', newPassword: 'new-password' });
  failed.flush({ code: 'wrongCurrentPassword' }, { status: 400, statusText: 'Bad Request' });
  expect(await dialog.getContentText()).toContain('profile.wrongCurrentPassword');

  await current.setValue('current-password');
  await submit.click();
  http
    .expectOne({ method: 'PUT', url: '/api/profile/password' })
    .flush(null, { status: 204, statusText: 'No Content' });
  await vi.waitFor(() => expect(fixture.componentInstance.passwordChanged()).toBe(true));
  expect(await documentLoader.hasHarness(MatDialogHarness)).toBe(false);
  http.verify();
});
