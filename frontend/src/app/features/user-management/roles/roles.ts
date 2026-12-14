import { NotificationOutlet } from '@shared/components';
import { Input } from '../../../shared/components/input/input';
import { CheckboxControl } from '../../../shared/components/checkbox/checkbox';
import { ButtonControl } from '../../../shared/components/button/button-control';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Component, DestroyRef, Injector, afterNextRender, computed, inject, OnInit, signal } from '@angular/core';
import { type CanDeactivateFn, RouterLink } from '@angular/router';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import type { CreateRoleDto, Privilege, Role, User } from '@shared/types';
import { forkJoin, type Subscription } from 'rxjs';
import { accessGroups, privilegeName, searchText } from '../access-catalog';

const newRole = (): CreateRoleDto => ({ name: '', description: '', privilegeIds: [] });

@Component({
  selector: 'app-roles',
  imports: [NotificationOutlet, Input, CheckboxControl, ButtonControl, RouterLink, TranslatePipe],
  templateUrl: './roles.html',
  styleUrl: './roles.scss',
})
export class RolesComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly translations = inject(TranslationService);
  private membersRequest?: Subscription;
  private readonly selectedId = signal<number | null>(null);
  protected readonly roles = signal<Role[]>([]);
  protected readonly catalog = signal<Privilege[]>([]);
  protected readonly roleQuery = signal('');
  protected readonly rightsQuery = signal('');
  protected readonly draft = signal(newRole());
  protected readonly creating = signal(false);
  protected readonly pendingSwitch = signal<number | 'new' | null>(null);
  protected readonly confirmingDelete = signal(false);
  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly members = signal<User[]>([]);
  protected readonly membersState = signal<'loading' | 'loaded' | 'error'>('loading');
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly saveError = signal<string | null>(null);
  protected readonly selected = computed(() => this.roles().find(role => role.id === this.selectedId()));

  protected readonly filteredRoles = computed(() => {
    const query = searchText(this.roleQuery());
    return this.orderedRoles().filter(role => searchText(role.name + ' ' + role.description).includes(query));
  });
  protected readonly groups = computed(() => accessGroups(this.catalog(), this.rightsQuery(), this.translate));
  protected readonly nameError = computed(() => {
    const target = this.draft().name.trim().toLocaleLowerCase();
    if (!target) return null;
    if (target === 'admin') return 'roles.reservedName';
    if (
      this.roles().some(
        role => (this.creating() || role.id !== this.selectedId()) && role.name.trim().toLocaleLowerCase() === target,
      )
    ) {
      return 'roles.duplicateName';
    }
    return null;
  });
  protected readonly dirty = computed(() => {
    const edit = this.draft();
    if (this.creating()) return !!(edit.name || edit.description);
    const original = this.selected();
    return (
      !!original &&
      !this.systemRole(original) &&
      (edit.name !== original.name ||
        edit.description !== original.description ||
        edit.privilegeIds.length !== original.privileges.length ||
        original.privileges.some(right => !edit.privilegeIds.includes(right.id)))
    );
  });

  private readonly translate = (key: string) => this.translations.translate(key);

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.loadError.set(null);
    forkJoin({
      roles: this.http.get<Role[]>('/api/users/roles'),
      rights: this.http.get<Privilege[]>('/api/users/privileges'),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ roles, rights }) => {
          this.roles.set(roles);
          this.catalog.set(rights);
          this.loading.set(false);
          this.applySelection(this.orderedRoles()[0]?.id ?? null);
        },
        error: (error: unknown) => {
          this.loadError.set(this.errorKey(error, 'roles.loadFailed'));
          this.loading.set(false);
        },
      });
  }

  protected loadMembers(roleId: number): void {
    this.membersRequest?.unsubscribe();
    this.membersState.set('loading');
    this.members.set([]);
    this.membersRequest = this.http
      .get<User[]>('/api/users', { params: { roleId } })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: members => {
          this.members.set(members);
          this.membersState.set('loaded');
        },
        error: () => this.membersState.set('error'),
      });
  }

  protected select(id: number | 'new'): void {
    if (this.busy() || (id === this.selectedId() && !this.creating()) || (id === 'new' && this.creating())) return;
    if (this.dirty()) {
      this.pendingSwitch.set(id);
      return;
    }
    this.applySelection(id);
  }

  protected discardAndSwitch(): void {
    const pending = this.pendingSwitch();
    if (pending !== null && !this.busy()) this.applySelection(pending);
  }

  protected cancelEdits(): void {
    this.applySelection(this.selectedId() ?? this.orderedRoles()[0]?.id ?? null);
  }

  protected label(right: Privilege): string {
    return privilegeName(right, this.translate);
  }

  protected systemRole(role: Role): boolean {
    return role.name === 'Admin';
  }

  protected setMetadata(field: 'name' | 'description', value: string): void {
    this.draft.update(current => ({ ...current, [field]: value }));
    this.clearFeedback();
  }

  protected toggleRight(id: number, checked: boolean): void {
    const role = this.selected();
    if (
      this.busy() ||
      this.creating() ||
      !role ||
      this.systemRole(role) ||
      !this.catalog().some(right => right.id === id)
    )
      return;
    this.draft.update(current => ({
      ...current,
      privilegeIds: checked
        ? [...new Set([...current.privilegeIds, id])]
        : current.privilegeIds.filter(value => value !== id),
    }));
    this.clearFeedback();
  }

  protected save(event: Event): void {
    event.preventDefault();
    const original = this.selected();
    const editing = !this.creating();
    const values = this.draft();
    if (
      this.busy() ||
      !values.name.trim() ||
      this.nameError() ||
      (editing && (!original || !this.dirty() || this.systemRole(original)))
    )
      return;
    this.busy.set(true);
    this.clearFeedback();
    const data = { ...values, name: values.name.trim(), description: values.description.trim() };
    const request =
      original && editing
        ? this.http.put<Role>('/api/users/roles/' + original.id, data)
        : this.http.post<Role>('/api/users/roles', { ...data, privilegeIds: [] });
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: role => {
        this.roles.update(roles => [...roles.filter(item => item.id !== role.id), role]);
        this.busy.set(false);
        this.applySelection(role.id);
        this.message.set(editing ? 'roles.saved' : 'roles.created');
      },
      error: (error: unknown) => {
        this.saveError.set(this.errorKey(error, 'roles.saveFailed'));
        this.busy.set(false);
      },
    });
  }

  protected deleteRole(): void {
    const role = this.selected();
    if (this.busy() || !this.confirmingDelete() || !role || this.systemRole(role)) return;
    this.busy.set(true);
    this.clearFeedback();
    this.http
      .delete('/api/users/roles/' + role.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.roles.update(roles => roles.filter(item => item.id !== role.id));
          this.busy.set(false);
          this.applySelection(this.orderedRoles()[0]?.id ?? null);
          this.message.set('roles.deleted');
        },
        error: (error: unknown) => {
          this.saveError.set(this.errorKey(error, 'roles.deleteFailed'));
          this.busy.set(false);
        },
      });
  }

  public confirmNavigation(): boolean {
    return !this.dirty() || window.confirm(this.translate('roles.discardWarning'));
  }

  private applySelection(id: number | 'new' | null): void {
    this.pendingSwitch.set(null);
    this.confirmingDelete.set(false);
    this.clearFeedback();
    this.rightsQuery.set('');
    if (id === 'new') {
      this.creating.set(true);
      this.draft.set(newRole());
      afterNextRender(() => document.getElementById('access-role-name')?.focus(), { injector: this.injector });
      return;
    }
    this.creating.set(false);
    this.selectedId.set(id);
    const role = this.selected();
    this.draft.set(
      role
        ? { name: role.name, description: role.description, privilegeIds: role.privileges.map(item => item.id) }
        : newRole(),
    );
    if (role) this.loadMembers(role.id);
  }

  private orderedRoles(): Role[] {
    return [...this.roles()].sort(
      (a, b) => Number(this.systemRole(b)) - Number(this.systemRole(a)) || a.name.localeCompare(b.name),
    );
  }

  private clearFeedback(): void {
    this.message.set(null);
    this.saveError.set(null);
  }

  private errorKey(error: unknown, fallback: string): string {
    return error instanceof HttpErrorResponse && error.status === 403 ? 'access.denied' : fallback;
  }
}

export const rolesUnsavedGuard: CanDeactivateFn<RolesComponent> = component => component.confirmNavigation();
