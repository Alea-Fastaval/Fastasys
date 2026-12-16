import { BreakpointObserver } from '@angular/cdk/layout';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterOutlet } from '@angular/router';
import { map } from 'rxjs';
import { ComponentLocale, Drawer, Layout, Sider, Sidebar, Toolbar } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';

const narrowScreen = '(max-width: 767px)';

@Component({
  selector: 'app-root',
  imports: [Drawer, Layout, Sider, RouterOutlet, Sidebar, Toolbar, TranslatePipe],
  templateUrl: './app.html',
  styleUrl: './app.scss',
})
export class App {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly breakpoints = inject(BreakpointObserver);
  private readonly translation = inject(TranslationService);
  private readonly nzI18n = inject(ComponentLocale);

  readonly showNavigation = computed(() => this.auth.isAuthenticated() && !this.accessPreviewPage());
  readonly narrow = toSignal(this.breakpoints.observe(narrowScreen).pipe(map(state => state.matches)), {
    initialValue: this.breakpoints.isMatched(narrowScreen),
  });
  readonly sidebarCollapsed = signal(false);
  readonly drawerOpen = signal(false);
  readonly navigationExpanded = computed(() => (this.narrow() ? this.drawerOpen() : !this.sidebarCollapsed()));
  private readonly pageData = computed(() => {
    if (!this.router.lastSuccessfulNavigation()) return undefined;
    let route = this.router.routerState.snapshot.root;
    while (route.firstChild) route = route.firstChild;
    return route.data;
  });
  readonly page = computed(() => (this.pageData()?.['page'] as readonly string[] | undefined) ?? []);
  readonly accessPreviewPage = computed(() => this.pageData()?.['accessPreviewPage'] === true);
  readonly standalonePage = computed(() => this.pageData()?.['standalonePage'] === true);

  constructor() {
    effect(() => this.nzI18n.setLanguage(this.translation.currentLang()));
    effect(() => {
      if (!this.narrow() || !this.showNavigation()) this.drawerOpen.set(false);
    });
  }

  public toggleNavigation(): void {
    if (this.narrow()) this.drawerOpen.update(open => !open);
    else this.sidebarCollapsed.update(collapsed => !collapsed);
  }
}
