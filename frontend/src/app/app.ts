import { BreakpointObserver } from '@angular/cdk/layout';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterOutlet } from '@angular/router';
import { NzDrawerModule } from 'ng-zorro-antd/drawer';
import { NzLayoutModule } from 'ng-zorro-antd/layout';
import { map } from 'rxjs';
import { Sidebar, Toolbar } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';

const narrowScreen = '(max-width: 767px)';

@Component({
  selector: 'app-root',
  imports: [NzDrawerModule, NzLayoutModule, RouterOutlet, Sidebar, Toolbar, TranslatePipe],
  templateUrl: './app.html',
  styleUrl: './app.scss',
})
export class App {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly breakpoints = inject(BreakpointObserver);

  readonly showNavigation = this.auth.isAuthenticated;
  readonly narrow = toSignal(this.breakpoints.observe(narrowScreen).pipe(map(state => state.matches)), {
    initialValue: this.breakpoints.isMatched(narrowScreen),
  });
  readonly sidebarCollapsed = signal(false);
  readonly drawerOpen = signal(false);
  readonly navigationExpanded = computed(() => (this.narrow() ? this.drawerOpen() : !this.sidebarCollapsed()));
  readonly page = computed<readonly string[]>(() => {
    if (!this.router.lastSuccessfulNavigation()) return [];
    let route = this.router.routerState.snapshot.root;
    while (route.firstChild) route = route.firstChild;
    return (route.data['page'] as readonly string[] | undefined) ?? [];
  });

  constructor() {
    effect(() => {
      if (!this.narrow() || !this.showNavigation()) this.drawerOpen.set(false);
    });
  }

  public toggleNavigation(): void {
    if (this.narrow()) this.drawerOpen.update(open => !open);
    else this.sidebarCollapsed.update(collapsed => !collapsed);
  }
}
