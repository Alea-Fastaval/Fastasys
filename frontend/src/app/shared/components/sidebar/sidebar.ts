import { Component, booleanAttribute, computed, inject, input, output } from '@angular/core';
import { Router, UrlTree, containsTree } from '@angular/router';
import { AuthService, TranslationService } from '@shared/services';
import { TranslatePipe } from '@shared/pipes';
import { Menu, MenuGroup, MenuLink } from '../menu/menu';
import { NavigationLink, navigation } from './navigation';

@Component({
  selector: 'app-sidebar',
  imports: [Menu, TranslatePipe],
  template: `
    <nav [attr.aria-label]="'nav.menu' | translate">
      <app-menu [items]="items()" [collapsed]="collapsed()" (navigated)="navigated.emit()" />
    </nav>
  `,
  styles: `
    :host {
      display: block;
      max-height: calc(100dvh - var(--fs-toolbar-offset, var(--fs-header-height)));
      overflow-y: auto;
    }
  `,
})
export class Sidebar {
  readonly collapsed = input(false, { transform: booleanAttribute });
  readonly navigated = output();
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  private readonly translation = inject(TranslationService);

  readonly items = computed<readonly (MenuLink | MenuGroup)[]>(() => {
    const current = this.router.lastSuccessfulNavigation()?.finalUrl;
    return navigation.flatMap<MenuLink | MenuGroup>(item => {
      if ('links' in item) {
        const children = item.links.filter(link => this.isAllowed(link)).map(link => this.menuLink(link));
        if (children.length === 0) return [];
        const active =
          children.find(link => !!link.queryParams && this.matches(current, link)) ??
          children.find(link => this.matches(current, link));
        return [
          {
            key: item.label,
            label: this.translation.translate(item.label),
            icon: item.icon,
            selected: item.activePaths?.some(
              path => !!current && containsTree(current, this.router.parseUrl(path), { queryParams: 'ignored' }),
            ),
            children: children.map(link => ({ ...link, selected: link === active })),
          },
        ];
      }
      if (!this.isAllowed(item)) return [];
      const link = this.menuLink(item);
      const activeChild = item.activePaths?.some(
        path => !!current && containsTree(current, this.router.parseUrl(path), { queryParams: 'ignored' }),
      );
      return [
        {
          ...link,
          icon: item.icon,
          selected: !!activeChild || this.matches(current, link),
        },
      ];
    });
  });

  private matches(current: UrlTree | undefined, link: MenuLink): boolean {
    if (!current || !link.route) return false;
    const destination = this.router.createUrlTree([link.route], { queryParams: link.queryParams });
    return containsTree(current, destination, {
      paths: 'exact',
      queryParams: link.queryParams ? 'subset' : 'ignored',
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
      queryParams: link.queryParams,
      dividerBefore: link.dividerBefore,
    };
  }
}
