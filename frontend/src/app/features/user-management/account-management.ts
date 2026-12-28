import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslatePipe } from '@shared/pipes';

@Component({
  selector: 'app-account-management',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, TranslatePipe],
  template: `
    <nav class="account-tabs" [attr.aria-label]="'nav.usersAndRoles' | translate">
      @for (tab of tabs; track tab.path) {
        <a [routerLink]="tab.path" routerLinkActive="active" ariaCurrentWhenActive="page">
          {{ tab.label | translate }}
        </a>
      }
    </nav>
    <router-outlet />
  `,
  styles: `
    :host {
      display: block;
      min-inline-size: 0;
      max-inline-size: 80rem;
    }

    .account-tabs {
      display: flex;
      flex-wrap: wrap;
      gap: var(--fs-space-2);
      border-bottom: 1px solid var(--fs-divider);
      margin-block-end: var(--fs-space-4);
    }

    .account-tabs a {
      display: inline-flex;
      align-items: center;
      min-block-size: 2.75rem;
      padding-inline: var(--fs-space-3);
      color: var(--fs-muted);
      font-weight: 600;
      text-decoration: none;
      border-bottom: 3px solid transparent;
      overflow-wrap: anywhere;
    }

    .account-tabs a:hover {
      color: var(--fs-text);
    }

    .account-tabs a.active {
      color: var(--fs-link);
      border-bottom-color: var(--fs-link);
    }
  `,
})
export class AccountManagementComponent {
  protected readonly tabs = [
    { path: 'users', label: 'nav.users' },
    { path: 'roles', label: 'nav.roles' },
  ] as const;
}
