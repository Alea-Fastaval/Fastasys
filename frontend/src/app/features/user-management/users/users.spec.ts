import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { UsersComponent } from './users';
import { User, Role } from '@shared/types';
import { describe, beforeEach, afterEach, it, expect } from 'vitest';

describe('UsersComponent', () => {
  let component: UsersComponent;
  let fixture: ComponentFixture<UsersComponent>;
  let httpMock: HttpTestingController;
  let query: BehaviorSubject<ReturnType<typeof convertToParamMap>>;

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
    query = new BehaviorSubject(convertToParamMap({}));
    await TestBed.configureTestingModule({
      imports: [UsersComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: query } },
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

  it('keeps unsaved user details when text selection finishes on the backdrop', () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);

    component.openEditUserModal(mockUsers[0]);
    component.formUser.firstName = 'Unsubmitted name';
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const field = page.querySelector<HTMLInputElement>('#users-firstName');
    const backdrop = page.querySelector<HTMLElement>('.modal-backdrop');
    if (!field || !backdrop) throw new Error('User form did not open');
    field.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }));
    backdrop.dispatchEvent(new MouseEvent('mouseup', { bubbles: true }));
    // For a drag from a child to an ancestor the click can target the ancestor.
    backdrop.click();

    expect(component.showUserModal()).toBe(true);
    expect(component.formUser.firstName).toBe('Unsubmitted name');
    page.querySelector<HTMLButtonElement>('.modal-actions button')?.click();
    expect(component.showUserModal()).toBe(false);
  });

  it('should toggle active status for a user', () => {
    handleInit();
    httpMock.expectOne('/api/users').flush(mockUsers);
    httpMock.expectOne('/api/users/roles').flush(mockRoles);

    component.toggleActive(mockUsers[0]);

    const toggleReq = httpMock.expectOne('/api/users/1/toggle-active');
    expect(toggleReq.request.method).toBe('POST');
    toggleReq.flush({ ...mockUsers[0], isActive: false });

    // Expect reload
    const reloadReq = httpMock.expectOne('/api/users');
    expect(reloadReq.request.method).toBe('GET');
    reloadReq.flush([{ ...mockUsers[0], isActive: false }]);

    expect(component.users()[0].isActive).toBe(false);
  });
});
