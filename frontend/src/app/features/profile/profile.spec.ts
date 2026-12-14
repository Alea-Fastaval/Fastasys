import '@angular/compiler';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { OverlayContainer } from '@angular/cdk/overlay';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '@shared/services';
import { assert, beforeEach, expect, it, vi } from 'vitest';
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

  await fixture.whenStable();
  const page: HTMLElement = fixture.nativeElement;
  expect(page.querySelector('[type="password"]')).toBeNull();
  const changePassword = page.querySelector<HTMLButtonElement>('.page-header button');
  assert(changePassword);
  changePassword.click();
  await fixture.whenStable();

  const overlay = TestBed.inject(OverlayContainer).getContainerElement();
  const close = overlay.querySelector<HTMLButtonElement>('.ant-modal-close');
  assert(close);
  close.click();
  await vi.waitFor(() => expect(overlay.querySelector('[role="dialog"]')).toBeNull());
  expect(fixture.componentInstance.passwordChanged()).toBe(false);
  http.expectNone({ method: 'PUT', url: '/api/profile/password' });

  changePassword.click();
  await fixture.whenStable();
  const dialog = overlay.querySelector('[role="dialog"]');
  assert(dialog);
  const submit = dialog.querySelector<HTMLButtonElement>('button[type="submit"]');
  assert(submit);
  expect(submit.disabled).toBe(true);

  async function setPassword(name: string, value: string): Promise<void> {
    const input = dialog?.querySelector<HTMLInputElement>(`input[name="${name}"]`);
    assert(input);
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  await setPassword('currentPassword', 'incorrect');
  await setPassword('newPassword', 'new-password');
  submit.click();

  const failed = http.expectOne({ method: 'PUT', url: '/api/profile/password' });
  expect(failed.request.body).toEqual({ currentPassword: 'incorrect', newPassword: 'new-password' });
  failed.flush({ code: 'wrongCurrentPassword' }, { status: 400, statusText: 'Bad Request' });
  await fixture.whenStable();
  expect(dialog.textContent).toContain('profile.wrongCurrentPassword');

  await setPassword('currentPassword', 'current-password');
  submit.click();
  http
    .expectOne({ method: 'PUT', url: '/api/profile/password' })
    .flush(null, { status: 204, statusText: 'No Content' });
  await vi.waitFor(() => expect(fixture.componentInstance.passwordChanged()).toBe(true));
  expect(overlay.querySelector('[role="dialog"]')).toBeNull();
  http.verify();
});
