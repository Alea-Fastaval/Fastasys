import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { catchError, of, switchMap, tap } from 'rxjs';
import { FestivalBudgetComponent } from '@features/festival-budget/festival-budget';
import { BUDGET_PRIVILEGES } from '@shared/types/finance-privileges';
import { Badge, Button } from '@shared/components';
import { navigation, type NavigationLink } from '@shared/components/sidebar/navigation';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';
import { UserAccessPreview } from '@shared/services/user-access-preview.service';
import type { Role } from '@shared/types';

interface AccountAccess {
  username: string;
  isActive: boolean;
  roles: Role[];
}

export function previewLinkStatus(account: AccountAccess, link: NavigationLink) {
  if (!link.path) return 'unimplemented';
  if (!account.isActive) return 'unavailable';
  if (account.roles.some(role => role.name === 'Admin')) return 'available';
  if (link.adminOnly) return 'unavailable';
  return !link.privileges ||
    account.roles.some(role => role.privileges.some(privilege => link.privileges?.includes(privilege.key)))
    ? 'available'
    : 'unavailable';
}

@Component({
  selector: 'app-user-access-preview-page',
  imports: [Badge, Button, TranslatePipe, FestivalBudgetComponent],
  templateUrl: './access-preview.html',
  styleUrl: './access-preview.scss',
})
export class UserAccessPreviewPage {
  private readonly auth = inject(AuthService);
  private readonly preview = inject(UserAccessPreview);
  private readonly route = inject(ActivatedRoute);
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly accountResult = signal<AccountAccess | null>(null);
  private readonly actorId = this.auth.currentUser()?.id;

  readonly account = computed(() => (this.canView() ? this.accountResult() : null));
  readonly failed = signal(false);
  readonly selectedSection = signal<'overview' | 'budget'>('overview');
  readonly targetId = signal<number | null>(null);
  readonly canOpenBudget = computed(() => {
    const account = this.account();
    return (
      !!account &&
      previewLinkStatus(account, { label: '', path: '/economy/budget', privileges: BUDGET_PRIVILEGES }) === 'available'
    );
  });
  readonly isTargetAdmin = computed(() => this.account()?.roles.some(role => role.name === 'Admin') ?? false);
  readonly menu = computed(() => {
    const account = this.account();
    if (!account) return [];
    return navigation.map(item => ({
      label: item.label,
      links: ('links' in item ? item.links : [item]).map(link => ({
        label: link.label,
        status: previewLinkStatus(account, link),
      })),
    }));
  });

  constructor() {
    this.destroyRef.onDestroy(() => this.preview.clear());
    this.route.paramMap
      .pipe(
        tap(() => {
          this.preview.clear();
          this.accountResult.set(null);
          this.failed.set(false);
          this.targetId.set(null);
          this.selectedSection.set('overview');
        }),
        switchMap(params => {
          const id = params.get('id');
          if (!id || !/^\d+$/.test(id) || !this.canView()) return of(null);
          this.targetId.set(Number(id));
          return this.http.get<AccountAccess>(`/api/users/${id}/access-preview`).pipe(catchError(() => of(null)));
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: account => {
          if (!account || !this.canView() || this.actorId === undefined) {
            this.failed.set(true);
            return;
          }
          this.accountResult.set(account);
          this.preview.show(this.actorId, account.username);
        },
        error: () => this.failed.set(true),
      });
  }

  private canView(): boolean {
    const actor = this.auth.currentUser();
    return !!actor && actor.id === this.actorId && actor.roles.includes('Admin');
  }
}
