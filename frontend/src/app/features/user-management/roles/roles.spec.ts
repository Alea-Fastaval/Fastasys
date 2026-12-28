import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import type { Role, Privilege, User } from '@shared/types';
import { describe, beforeEach, afterEach, it, expect } from 'vitest';
import { RolesComponent } from './roles';

const catalog: Privilege[] = [
  { id: 1, name: 'View Users', key: 'users_view' },
  { id: 2, name: 'Check in Participant', key: 'checkin_edit' },
  { id: 3, name: 'Edit Email Templates', key: 'email_template_edit' },
  { id: 4, name: 'Original future capability', key: 'special_action' },
];
const admin: Role = { id: 1, name: 'Admin', description: 'System role', privileges: [] };
const organizer: Role = { id: 2, name: 'Organizer', description: 'Event organizer', privileges: [catalog[0]] };
const member: User = {
  id: 20,
  username: 'helper',
  firstName: 'Test',
  lastName: 'Member',
  email: 'private@example.invalid',
  createdAt: '',
  isActive: true,
  roles: [organizer],
};

describe('RolesComponent', () => {
  let fixture: ComponentFixture<RolesComponent>;
  let http: HttpTestingController;
  let host: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [RolesComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    fixture = TestBed.createComponent(RolesComponent);
    host = fixture.nativeElement as HTMLElement;
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function query<T extends HTMLElement>(selector: string): T {
    const element = host.querySelector<T>(selector);
    if (!element) throw Error('Missing ' + selector);
    return element;
  }

  function flushMembers(id: number, users: User[] = []): void {
    http.expectOne({ method: 'GET', url: '/api/users?roleId=' + id }).flush(users);
    fixture.detectChanges();
  }

  function setup(): void {
    fixture.detectChanges();
    http
      .expectOne('/assets/i18n/en.json')
      .flush({ roles: { fullAccess: 'Always has full access', saved: 'Changes saved.' } });
    http.expectOne({ method: 'GET', url: '/api/users/roles' }).flush([organizer, admin]);
    http.expectOne({ method: 'GET', url: '/api/users/privileges' }).flush(catalog);
    flushMembers(admin.id);
  }

  function click(selector: string): void {
    query<HTMLElement>(selector).click();
    fixture.detectChanges();
  }

  function fill(selector: string, value: string): void {
    const field = query<HTMLInputElement>(selector);
    field.value = value;
    field.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
  }

  function openOrganizer(): void {
    click('.role-link:not([aria-current])');
    flushMembers(organizer.id, [member]);
  }

  it('gives Admin a locked, full-access view instead of permission checkboxes', () => {
    setup();
    expect(query('.system-card').textContent).toContain('Always has full access');
    expect(host.querySelector('input[type="checkbox"], form.editor, .danger-action')).toBeNull();
    expect(host.querySelector('a[href="/user-management/rights"]')).toBeNull();
    expect(query('a[href="/user-management/users?roleId=1"]')).toBeTruthy();
  });

  it('shows assigned users and lets an administrator explicitly save the real catalog rights and role label', () => {
    setup();
    openOrganizer();
    expect(query('.members-list').textContent).toContain('Test Member');
    expect(query('.members-list').textContent).not.toContain('private@example.invalid');
    expect(host.querySelectorAll('input[type="checkbox"]')).toHaveLength(catalog.length);
    expect(query<HTMLInputElement>('#access-right-1').checked).toBe(true);
    expect(query<HTMLInputElement>('#access-right-3').checked).toBe(false);
    click('#access-right-3');
    fill('#access-role-name', 'Organizing team');
    fill('#access-role-description', 'Current event staff');
    http.expectNone({ method: 'PUT', url: '/api/users/roles/2' });
    click('button[type="submit"]');
    const save = http.expectOne({ method: 'PUT', url: '/api/users/roles/2' });
    expect(save.request.body).toEqual({
      name: 'Organizing team',
      description: 'Current event staff',
      privilegeIds: [1, 3],
    });
    save.flush({
      ...organizer,
      name: 'Organizing team',
      description: 'Current event staff',
      privileges: [catalog[0], catalog[2]],
    });
    flushMembers(organizer.id, [member]);
    expect(document.querySelector('.fastasys-notification--success')?.textContent).toContain('Changes saved.');
  });

  it('only displays readable permission names while allowing searches by key', () => {
    setup();
    openOrganizer();
    expect(query('.access-groups').textContent).toContain('Edit Email Templates');
    expect(query('.access-groups').textContent).not.toContain('email_template_edit');
    fill('#access-role-rights-search', 'email_template_edit');
    expect(host.querySelectorAll('.right-option')).toHaveLength(1);
    expect(query('.right-option').textContent).toContain('Edit Email Templates');
  });

  it('retains the unsaved draft after a failed save and requires a decision before switching roles', () => {
    setup();
    openOrganizer();
    click('#access-right-2');
    click('button[type="submit"]');
    http.expectOne({ method: 'PUT', url: '/api/users/roles/2' }).flush({}, { status: 500, statusText: 'Server error' });
    fixture.detectChanges();
    expect(document.querySelector('.fastasys-notification--error')?.textContent).toContain('roles.saveFailed');
    expect(query<HTMLInputElement>('#access-right-2').checked).toBe(true);
    click('.role-link:not([aria-current])');
    expect(query('.notice.warning').textContent).toContain('roles.discardWarning');
    expect(query<HTMLInputElement>('#access-right-2').checked).toBe(true);
    click('.notice.warning button.danger-action');
    flushMembers(admin.id);
    expect(query('.system-card')).toBeTruthy();
  });

  it('creates new roles with no assigned permissions and reserves the system role name', () => {
    setup();
    click('.role-nav .primary');
    expect(host.querySelector('input[type="checkbox"]')).toBeNull();
    fill('#access-role-name', 'Admin');
    expect(query<HTMLButtonElement>('button[type="submit"]').disabled).toBe(true);
    fill('#access-role-name', 'New team');
    click('button[type="submit"]');
    const create = http.expectOne({ method: 'POST', url: '/api/users/roles' });
    expect(create.request.body).toEqual({ name: 'New team', description: '', privilegeIds: [] });
    create.flush({ id: 3, name: 'New team', description: '', privileges: [] });
    flushMembers(3);
    expect(query<HTMLInputElement>('#access-role-name').value).toBe('New team');
  });

  it('does not delete a custom role until deletion is confirmed', () => {
    setup();
    openOrganizer();
    click('.role-detail .danger-action');
    http.expectNone({ method: 'DELETE', url: '/api/users/roles/2' });
    click('.role-detail .danger-action');
    http.expectOne({ method: 'DELETE', url: '/api/users/roles/2' }).flush({});
    flushMembers(admin.id);
    expect(query('.system-card')).toBeTruthy();
    expect(query('.role-list').textContent).not.toContain('Organizer');
  });
});
