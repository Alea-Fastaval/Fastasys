import { NzCheckboxModule } from 'ng-zorro-antd/checkbox';
import { Component, DestroyRef, OnInit, signal, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient, HttpParams } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import type { Subscription } from 'rxjs';
import { FormsModule } from '@angular/forms';

import { NzModalModule } from 'ng-zorro-antd/modal';
import { NzTableModule } from 'ng-zorro-antd/table';
import { User, Role, CreateUserDto, UpdateUserDto } from '@shared/types';
import { Badge, Button, Input, Checkbox, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';

@Component({
  selector: 'app-users',
  imports: [
    Select, SelectChoice, Button,
    Input,
    Checkbox,
    NzCheckboxModule,
    CommonModule,
    FormsModule,
    NzTableModule,
    Badge,
    NzModalModule,
    TranslatePipe,
  ],
  templateUrl: './users.html',
  styleUrl: './users.scss',
})
export class UsersComponent implements OnInit {
  private readonly http = inject(HttpClient);

  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private usersRequest?: Subscription;
  public readonly roleFilter = signal<number | null>(null);
  public readonly users = signal<User[]>([]);
  public readonly availableRoles = signal<Role[]>([]);
  public readonly showUserModal = signal<boolean>(false);
  public readonly editingUserId = signal<number | null>(null);

  public searchQuery = '';

  public formUser: CreateUserDto = {
    username: '',
    password: '',
    email: '',
    firstName: '',
    lastName: '',
    isActive: true,
    roleIds: [],
  };

  ngOnInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(params => {
      const current = params.get('roleId');
      const id = current && /^[0-9]+$/.test(current) ? Number(current) : null;
      this.roleFilter.set(id !== null && Number.isSafeInteger(id) && id > 0 ? id : null);
      this.loadUsers();
    });
    this.loadRoles();
  }

  public setRoleFilter(role: number | null): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { roleId: role },
      queryParamsHandling: 'merge',
    });
  }

  public loadUsers(): void {
    this.usersRequest?.unsubscribe();
    let params = new HttpParams();
    if (this.searchQuery.trim()) params = params.set('search', this.searchQuery.trim());
    const role = this.roleFilter();
    if (role !== null) params = params.set('roleId', role);
    this.usersRequest = this.http
      .get<User[]>('/api/users', { params })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: data => this.users.set(data),
        error: err => console.error('Failed to load users:', err),
      });
  }

  public loadRoles(): void {
    this.http.get<Role[]>('/api/users/roles').subscribe({
      next: data => this.availableRoles.set(data),
      error: err => console.error('Failed to load roles:', err),
    });
  }

  public openCreateUserModal(): void {
    this.editingUserId.set(null);
    this.formUser = {
      username: '',
      password: '',
      email: '',
      firstName: '',
      lastName: '',
      isActive: true,
      roleIds: [],
    };
    this.showUserModal.set(true);
  }

  public openEditUserModal(user: User): void {
    this.editingUserId.set(user.id);
    this.formUser = {
      username: user.username,
      password: '',
      email: user.email,
      firstName: user.firstName,
      lastName: user.lastName,
      isActive: user.isActive,
      roleIds: user.roles.map(r => r.id),
    };
    this.showUserModal.set(true);
  }

  public closeUserModal(): void {
    this.showUserModal.set(false);
  }

  public isRoleSelectedForUser(roleId: number): boolean {
    return this.formUser.roleIds.includes(roleId);
  }

  public toggleUserRoleSelection(roleId: number, checked: boolean): void {
    if (checked) {
      if (!this.formUser.roleIds.includes(roleId)) {
        this.formUser.roleIds.push(roleId);
      }
    } else {
      this.formUser.roleIds = this.formUser.roleIds.filter(id => id !== roleId);
    }
  }

  public saveUser(): void {
    const id = this.editingUserId();
    if (id) {
      const updateDto: UpdateUserDto = {
        email: this.formUser.email,
        firstName: this.formUser.firstName,
        lastName: this.formUser.lastName,
        isActive: this.formUser.isActive,
        password: this.formUser.password || undefined,
        roleIds: this.formUser.roleIds,
      };
      this.http.put<User>(`/api/users/${id}`, updateDto).subscribe({
        next: () => {
          this.closeUserModal();
          this.loadUsers();
        },
        error: err => console.error('Failed to update user:', err),
      });
    } else {
      this.http.post<User>('/api/users', this.formUser).subscribe({
        next: () => {
          this.closeUserModal();
          this.loadUsers();
        },
        error: err => console.error('Failed to create user:', err),
      });
    }
  }

  public toggleActive(user: User): void {
    this.http.post<User>(`/api/users/${user.id}/toggle-active`, {}).subscribe({
      next: () => this.loadUsers(),
      error: err => console.error('Failed to toggle active status:', err),
    });
  }
}
