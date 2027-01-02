import { Component, booleanAttribute, computed, effect, inject, input, output } from '@angular/core';
import { Router, UrlTree, containsTree } from '@angular/router';
import { AuthService, TranslationService } from '@shared/services';
import { DashboardLiveStatus } from '../../services/dashboard-live.service';
import { LODGING_VIEW } from '@shared/types/module-privileges';
import { EMPTY, catchError, switchMap, timer } from 'rxjs';
import { LodgingApi, SleepPlanningStatus } from '@features/lodging/public-api';
import { TranslatePipe } from '@shared/pipes';
import { Menu, MenuGroup, MenuLink } from '../menu/menu';
import { NavigationLink, navigation } from './navigation';

@Component({
  selector: 'app-sidebar',
  imports: [Menu, TranslatePipe],
  host: { '[class.sidebar-fill]': 'anchorAdmin()' },
  template: `
    <nav [attr.aria-label]="'nav.menu' | translate">
      <app-menu
        [items]="items()"
        [collapsed]="collapsed()"
        [bottomAlignedKey]="anchorAdmin() ? 'nav.admin' : undefined"
        (navigated)="navigated.emit()"
      />
    </nav>
  `,
  styles: `
    :host {
      display: block;
      max-height: calc(100dvh - var(--fs-toolbar-offset, var(--fs-header-height)));
      overflow-y: auto;
    }

    :host(.sidebar-fill) {
      height: calc(100dvh - var(--fs-toolbar-offset, var(--fs-header-height)));
    }

    :host(.sidebar-fill) nav,
    :host(.sidebar-fill) app-menu {
      display: flex;
      flex-direction: column;
      flex: 1;
    }

    :host(.sidebar-fill) nav {
      min-height: 100%;
    }
  `,
})
export class Sidebar {
  readonly collapsed = input(false, { transform: booleanAttribute });
  readonly anchorAdmin = input(false, { transform: booleanAttribute });
  readonly navigated = output();
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  private readonly translation = inject(TranslationService);
  private readonly dashboardStatus = inject(DashboardLiveStatus);

  private readonly lodgingApi = inject(LodgingApi);
  private readonly lodging = inject(SleepPlanningStatus);
  private readonly lodgingWarning = computed(() =>
    (this.lodging.conflictCount() ?? 0) > 0 ? this.translation.translate('nav.lodgingConflict') : undefined,
  );

  constructor() {
    effect(onCleanup => {
      const user = this.auth.currentUser();
      const session = this.auth.accessPreview();
      this.lodging.refreshRequest();
      if (!user || !this.auth.isAuthenticated() || !this.auth.hasPrivilege(...LODGING_VIEW)) {
        this.lodging.conflictCount.set(null);
        return;
      }

      // Reload after changes and periodically while staff are planning in another browser.
      const checks = timer(0, 60_000)
        .pipe(switchMap(() => this.lodgingApi.conflicts().pipe(catchError(() => EMPTY))))
        .subscribe(conflicts => {
          if (this.auth.currentUser()?.id === user.id && this.auth.accessPreview() === session) {
            this.lodging.conflictCount.set(conflicts.length);
          }
        });
      onCleanup(() => checks.unsubscribe());
    });
  }

  readonly items = computed<readonly (MenuLink | MenuGroup)[]>(() => {
    const current = this.router.lastSuccessfulNavigation()?.finalUrl;
    const items = navigation.flatMap<MenuLink | MenuGroup>(item => {
      if ('links' in item) {
        const allowed = item.links.filter(link => this.isAllowed(link));
        const children = allowed.map(link => this.menuLink(link));
        if (children.length === 0) return [];
        const active =
          children.find(link => !!link.queryParams && this.matches(current, link)) ??
          children.find(
            (link, index) => this.matches(current, link) || this.matchesActivePaths(current, allowed[index]),
          );
        return [
          {
            key: item.label,
            label: this.translation.translate(item.label),
            icon: item.icon,
            warningLabel: children.find(link => !!link.warningLabel)?.warningLabel,
            selected: item.activePaths?.some(
              path => !!current && containsTree(current, this.router.parseUrl(path), { queryParams: 'ignored' }),
            ),
            children: children.map(link => ({ ...link, selected: link === active })),
          },
        ];
      }
      if (!this.isAllowed(item)) return [];
      const link = this.menuLink(item);
      const activeChild = this.matchesActivePaths(current, item);
      const selected = !!activeChild || this.matches(current, link);
      return [
        {
          ...link,
          icon: item.icon,
          selected,
          status: selected && item.label === 'nav.overview' ? this.dashboardMenuStatus() : undefined,
        },
      ];
    });
    if (this.auth.isAuthenticated() && !this.auth.accessPreview()) {
      const adminIndex = items.findIndex(item => item.key === 'nav.admin');
      items.splice(adminIndex < 0 ? items.length : adminIndex, 0, {
        key: 'feedback',
        label: this.translation.translate('feedback.beta'),
        buttonSubtitle: this.translation.translate('feedback.button'),
        buttonAriaLabel: this.translation.translate('feedback.buttonLabel'),
        route: '/feedback',
      });
    }
    return items;
  });

  private dashboardMenuStatus(): MenuLink['status'] {
    switch (this.dashboardStatus.state()) {
      case 'live':
        return {
          tone: 'live',
          label: this.translation.translate('dashboard.live'),
          description: this.translation.translate('dashboard.live'),
        };
      case 'reconnecting':
        return {
          tone: 'muted',
          label: this.translation.translate('dashboard.connectingLabel'),
          description: this.dashboardStatus.hasConnected()
            ? this.translation.translate('dashboard.liveUnavailable')
            : this.translation.translate('dashboard.connectingDescription'),
        };
      case 'stale':
        return {
          tone: 'stale',
          label: this.translation.translate('dashboard.staleLabel'),
          description: this.translation.translate('dashboard.stale'),
        };
      case 'preview':
        return {
          tone: 'muted',
          label: this.translation.translate('dashboard.previewLabel'),
          description: this.translation.translate('dashboard.previewUnavailable'),
        };
      default:
        return undefined;
    }
  }

  private matchesActivePaths(current: UrlTree | undefined, link: NavigationLink): boolean {
    return !!link.activePaths?.some(
      path => !!current && containsTree(current, this.router.parseUrl(path), { queryParams: 'ignored' }),
    );
  }

  private matches(current: UrlTree | undefined, link: MenuLink): boolean {
    if (!current || !link.route) return false;
    const destination = this.router.createUrlTree([link.route], { queryParams: link.queryParams });
    return containsTree(current, destination, {
      paths: 'exact',
      queryParams: link.queryParams && link.key !== 'nav.lodging' ? 'subset' : 'ignored',
    });
  }

  private isAllowed(link: NavigationLink): boolean {
    if (link.adminOnly && !this.auth.currentUser()?.roles.includes('Admin')) return false;
    return !link.privileges || this.auth.hasPrivilege(...link.privileges);
  }

  private menuLink(link: NavigationLink): MenuLink {
    return {
      key: link.label,
      label: this.translation.translate(link.label),
      icon: link.icon,
      route: link.path,
      queryParams: link.label === 'nav.lodging' && this.lodgingWarning() ? { conflicts: '1' } : link.queryParams,
      warningLabel: link.label === 'nav.lodging' ? this.lodgingWarning() : undefined,
      dividerBefore: link.dividerBefore,
    };
  }
}
