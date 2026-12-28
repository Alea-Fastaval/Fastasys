import { Component, DestroyRef, OnInit, computed, signal, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient, HttpParams } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import type { Subscription } from 'rxjs';
import { FormsModule } from '@angular/forms';

import { User, Role, CreateUserDto, UpdateUserDto } from '@shared/types';
import {
  Modal,
  Table,
  Badge,
  Button,
  Input,
  Checkbox,
  Switch,
  Select,
  SelectChoice,
  Notifications,
} from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';

@Component({
  selector: 'app-users',
  imports: [
    Modal,
    Table,
    Select,
    SelectChoice,
    Button,
    Input,
    Checkbox,
    Switch,
    CommonModule,
    FormsModule,
    Badge,
    TranslatePipe,
  ],
  templateUrl: './users.html',
  styleUrl: './users.scss',
})
export class UsersComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly notifications = inject(Notifications);
  private readonly auth = inject(AuthService);
  public readonly startingPreview = signal(false);
  public readonly canStartPreview = computed(
    () => !this.auth.accessPreview?.() && !!this.auth.currentUser()?.roles.includes('Admin'),
  );

  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private usersRequest?: Subscription;
  public readonly roleFilter = signal<number | null>(null);
  public readonly users = signal<User[]>([]);
  public readonly availableRoles = signal<Role[]>([]);
  public readonly showUserModal = signal<boolean>(false);
  public readonly creatingUser = signal(false);
  public readonly editingUserId = signal<number | null>(null);
  public readonly deleteTarget = signal<User | null>(null);
  public readonly deletingUser = signal(false);
  public readonly ownUserId = computed(() => this.auth.currentUser()?.id ?? null);

  public searchQuery = '';

  public formUser: CreateUserDto = {
    username: '',
    password: '',
    sendWelcomeEmail: true,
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
      sendWelcomeEmail: true,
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

  public setWelcomeEmail(checked: boolean): void {
    this.formUser.sendWelcomeEmail = checked && this.formUser.isActive;
    if (this.formUser.sendWelcomeEmail) this.formUser.password = '';
  }

  public setAccountActive(active: boolean): void {
    this.formUser.isActive = active;
    if (!active) this.setWelcomeEmail(false);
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
          this.notifications.showTranslated('success', 'users.updateSucceeded');
        },
        error: err =>
          this.notifications.showTranslated('error', this.accountError(err.error?.code, 'users.updateFailed')),
      });
    } else {
      if (this.creatingUser()) return;
      this.creatingUser.set(true);
      this.http.post<User>('/api/users', this.formUser).subscribe({
        next: user => {
          this.creatingUser.set(false);
          this.closeUserModal();
          this.loadUsers();
          if (user.welcomeEmailStatus === 'sent') {
            this.notifications.showTranslated('success', 'users.welcomeEmailSent');
          } else if (user.welcomeEmailStatus === 'failed') {
            this.notifications.showTranslated('error', 'users.welcomeEmailFailed', undefined, { persist: true });
          }
        },
        error: err => {
          this.creatingUser.set(false);
          const code = err.error?.code;
          const reason = err.error?.reason;
          const message =
            code === 'welcomeEmailUnavailable'
              ? reason === 'smtp'
                ? 'users.welcomeEmailSmtpUnavailable'
                : reason === 'loginUrl'
                  ? 'users.welcomeEmailLoginUrlUnavailable'
                  : 'users.welcomeEmailUnavailable'
              : code === 'invalidWelcomeEmailUser'
                ? 'users.invalidWelcomeEmailUser'
                : 'users.createFailed';
          this.notifications.showTranslated('error', message, undefined, { persist: true });
        },
      });
    }
  }

  public startPreview(user: User): void {
    if (!this.canStartPreview() || !user.isActive || this.startingPreview()) return;
    this.startingPreview.set(true);
    this.auth
      .startAccessPreview(user.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => window.location.replace('/'),
        error: () => {
          this.startingPreview.set(false);
          this.notifications.showTranslated('error', 'accessPreview.startFailed');
        },
      });
  }

  public requestDelete(user: User): void {
    if (user.id === this.ownUserId() || this.deletingUser()) return;
    this.deleteTarget.set(user);
  }

  public cancelDelete(): void {
    if (!this.deletingUser()) this.deleteTarget.set(null);
  }

  public deleteUser(): void {
    const target = this.deleteTarget();
    if (!target || target.id === this.ownUserId() || this.deletingUser()) return;
    this.deletingUser.set(true);
    this.http.delete<null>(`/api/users/${target.id}`).subscribe({
      next: () => {
        this.deletingUser.set(false);
        this.deleteTarget.set(null);
        this.loadUsers();
        this.notifications.showTranslated('success', 'users.deleteSucceeded');
      },
      error: err => {
        this.deletingUser.set(false);
        this.notifications.showTranslated('error', this.accountError(err.error?.code, 'users.deleteFailed'));
      },
    });
  }

  private accountError(code: unknown, fallback: string): string {
    if (code === 'cannotDisableOwnAccount') return 'users.cannotDisableOwnAccount';
    if (code === 'lastActiveAdmin') return 'users.lastActiveAdmin';
    if (code === 'userHasReferences') return 'users.userHasReferences';
    return fallback;
  }
}
