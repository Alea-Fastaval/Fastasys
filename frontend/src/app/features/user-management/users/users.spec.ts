import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { NzModalComponent } from 'ng-zorro-antd/modal';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { UsersComponent } from './users';
import { User, Role } from '@shared/types';
import { Notifications } from '@shared/components';
import { describe, beforeEach, afterEach, it, expect, vi } from 'vitest';

describe('UsersComponent', () => {
  let component: UsersComponent;
  let fixture: ComponentFixture<UsersComponent>;
  let httpMock: HttpTestingController;
  let query: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  const showTranslated = vi.fn();

  const mockRoles: Role[] = [
    { id: 1, name: 'Admin', description: 'Administrator', privileges: [] },
    { id: 2, name: 'Organizer', description: 'Event organizer', privileges: [] },
  ];

  const mockUsers: User[] = [
    {
      id: 1,
      username: 'admin',
      email: 'admin@fastaval.dk',
      firstName: 'Admin',
      lastName: 'User',
      isActive: true,
      createdAt: '2026-08-08T00:00:00Z',
      roles: [mockRoles[0]],
    },
  ];

  beforeEach(async () => {
    showTranslated.mockClear();
    query = new BehaviorSubject(convertToParamMap({}));
    await TestBed.configureTestingModule({
      imports: [UsersComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: query } },
        { provide: Notifications, useValue: { showTranslated } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(UsersComponent);
    component = fixture.componentInstance;
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  const handleInit = () => {
    fixture.detectChanges();
    httpMock.expectOne('/assets/i18n/en.json').flush({});
  };

  it('should load users and roles on initialization', () => {
    handleInit();

    const usersReq = httpMock.expectOne('/api/users');
    expect(usersReq.request.method).toBe('GET');
    usersReq.flush(mockUsers);

    const rolesReq = httpMock.expectOne('/api/users/roles');
    expect(rolesReq.request.method).toBe('GET');
    rolesReq.flush(mockRoles);

    expect(component.users().length).toBe(1);
    expect(component.users()[0].username).toBe('admin');
    expect(component.availableRoles().length).toBe(2);
  });

  it('renders the user list with compact table cells and row actions', async () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);
    await fixture.whenStable();

    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.ant-table.ant-table-small tbody tr')).not.toBeNull();
    expect(root.querySelectorAll('.user-row-actions button.ant-btn-sm')).toHaveLength(2);
  });

  it('uses the role deep link and does not assign roles to newly created users by default', () => {
    query.next(convertToParamMap({ roleId: '2' }));
    handleInit();
    httpMock.expectOne('/api/users?roleId=2').flush([]);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);
    expect(component.roleFilter()).toBe(2);

    component.openCreateUserModal();
    expect(component.formUser.roleIds).toEqual([]);
    component.openEditUserModal(mockUsers[0]);
    expect(component.formUser.roleIds).toEqual([1]);
  });

  it('uses the standard cancellable modal for the user form', () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);

    component.openEditUserModal(mockUsers[0]);
    fixture.detectChanges();

    const modal = fixture.debugElement.query(By.directive(NzModalComponent)).injector.get(NzModalComponent);
    expect(component.showUserModal()).toBe(true);
    modal.nzOnCancel.emit();
    expect(component.showUserModal()).toBe(false);
  });

  it('confirms the saved edit even when the user disappears from a filtered list', () => {
    query.next(convertToParamMap({ roleId: '1' }));
    handleInit();
    httpMock.expectOne('/api/users?roleId=1').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);

    component.openEditUserModal(mockUsers[0]);
    component.toggleUserRoleSelection(1, false);
    component.saveUser();

    const update = httpMock.expectOne('/api/users/1');
    expect(update.request.method).toBe('PUT');
    expect(update.request.body.roleIds).toEqual([]);
    expect(showTranslated).not.toHaveBeenCalled();

    update.flush({ ...mockUsers[0], roles: [] });
    httpMock.expectOne('/api/users?roleId=1').flush([]);

    expect(component.showUserModal()).toBe(false);
    expect(component.users()).toEqual([]);
    expect(showTranslated).toHaveBeenCalledExactlyOnceWith('success', 'users.updateSucceeded');
  });

  it('reports an unsuccessful edit and keeps the form open', () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);

    component.openEditUserModal(mockUsers[0]);
    component.formUser.firstName = 'New name';
    component.saveUser();
    httpMock.expectOne('/api/users/1').flush(null, { status: 500, statusText: 'Server Error' });

    expect(component.showUserModal()).toBe(true);
    expect(component.formUser.firstName).toBe('New name');
    expect(showTranslated).toHaveBeenCalledExactlyOnceWith('error', 'users.updateFailed');
    httpMock.expectNone('/api/users');
  });

  it('defaults to a generated password on new active users and preserves the delivery failure result', () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);
    component.openCreateUserModal();
    expect(component.formUser.sendWelcomeEmail).toBe(true);
    component.setWelcomeEmail(false);
    component.formUser.password = 'unused-test-value';
    component.setWelcomeEmail(true);
    expect(component.formUser.password).toBe('');
    component.saveUser();
    component.saveUser();
    const create = httpMock.expectOne('/api/users');
    expect(create.request.body.sendWelcomeEmail).toBe(true);
    expect(create.request.body.isActive).toBe(true);
    expect(create.request.body.password).toBe('');
    create.flush({ ...mockUsers[0], welcomeEmailStatus: 'failed' });
    httpMock.expectOne('/api/users').flush(mockUsers);
    expect(component.showUserModal()).toBe(false);
    expect(showTranslated).toHaveBeenCalledExactlyOnceWith('error', 'users.welcomeEmailFailed', undefined, {
      persist: true,
    });
    component.openCreateUserModal();
    expect(component.formUser.sendWelcomeEmail).toBe(true);
  });

  it('shows the activation switch only when editing a user', async () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);
    component.openCreateUserModal();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(document.body.querySelector('#users-firstName')).not.toBeNull();
    expect(document.body.querySelector('app-switch')).toBeNull();

    component.openEditUserModal(mockUsers[0]);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(document.body.querySelector('app-switch button[role="switch"]')).not.toBeNull();
  });

  it('always creates active users, including when a manual password is selected', () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);
    component.openEditUserModal({ ...mockUsers[0], isActive: false });
    component.openCreateUserModal();
    expect(component.formUser.isActive).toBe(true);
    expect(component.formUser.sendWelcomeEmail).toBe(true);

    component.setAccountActive(false);
    expect(component.formUser.isActive).toBe(true);
    expect(component.formUser.sendWelcomeEmail).toBe(true);

    component.setWelcomeEmail(false);
    component.formUser.password = 'synthetic-manual-password';
    component.saveUser();
    const create = httpMock.expectOne('/api/users');
    expect(create.request.body.sendWelcomeEmail).toBe(false);
    expect(create.request.body.isActive).toBe(true);
    create.flush(mockUsers[0]);
    httpMock.expectOne('/api/users').flush(mockUsers);
  });

  it.each([
    ['smtp', 'users.welcomeEmailSmtpUnavailable'],
    ['loginUrl', 'users.welcomeEmailLoginUrlUnavailable'],
  ])('reports %s preflight failure while preserving the form', (reason, message) => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);
    component.openCreateUserModal();
    component.saveUser();
    httpMock
      .expectOne('/api/users')
      .flush({ code: 'welcomeEmailUnavailable', reason }, { status: 400, statusText: 'Bad Request' });
    expect(component.showUserModal()).toBe(true);
    expect(showTranslated).toHaveBeenCalledExactlyOnceWith('error', message, undefined, { persist: true });
    httpMock.expectNone('/api/users');
  });

  it('edits account status only as part of saving the modal', () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);
    component.openEditUserModal(mockUsers[0]);
    component.setAccountActive(false);
    expect(component.formUser.isActive).toBe(false);
    httpMock.expectNone('/api/users/1/toggle-active');
    httpMock.expectNone('/api/users/1');
    component.saveUser();
    const update = httpMock.expectOne('/api/users/1');
    expect(update.request.method).toBe('PUT');
    expect(update.request.body.isActive).toBe(false);
    update.flush({ ...mockUsers[0], isActive: false });
    httpMock.expectOne('/api/users').flush([{ ...mockUsers[0], isActive: false }]);
    expect(component.users()[0].isActive).toBe(false);
  });

  it('requires an explicit confirmation, then deletes and refreshes the user list once', () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);
    component.requestDelete(mockUsers[0]);
    expect(component.deleteTarget()?.id).toBe(1);
    httpMock.expectNone('/api/users/1');
    component.cancelDelete();
    expect(component.deleteTarget()).toBeNull();
    component.requestDelete(mockUsers[0]);
    component.deleteUser();
    component.deleteUser();
    const deletion = httpMock.expectOne('/api/users/1');
    expect(deletion.request.method).toBe('DELETE');
    deletion.flush(null, { status: 204, statusText: 'No Content' });
    httpMock.expectOne('/api/users').flush([]);
    expect(component.users()).toEqual([]);
    expect(component.deleteTarget()).toBeNull();
    expect(showTranslated).toHaveBeenCalledExactlyOnceWith('success', 'users.deleteSucceeded');
  });

  it('explains why a user with history must be deactivated instead of deleted', () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);
    component.requestDelete(mockUsers[0]);
    component.deleteUser();
    httpMock.expectOne('/api/users/1').flush({ code: 'userHasReferences' }, { status: 409, statusText: 'Conflict' });
    expect(component.deleteTarget()?.id).toBe(1);
    expect(showTranslated).toHaveBeenCalledExactlyOnceWith('error', 'users.userHasReferences');
    httpMock.expectNone('/api/users');
  });
});
