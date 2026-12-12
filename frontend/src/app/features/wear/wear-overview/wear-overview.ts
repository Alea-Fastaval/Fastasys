import { Component, computed, inject, signal } from '@angular/core';
import { type CanActivateFn, Router, RouterLink } from '@angular/router';
import { Button } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';
import { WEAR_HANDOUT_PRIVILEGE, WEAR_PRIVILEGES, WEAR_ORDER_LINKS } from '../wear-links';
import { WearTypesComponent } from '../wear-types/wear-types';

export const wearWorkspaceGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (auth.hasPrivilege(...WEAR_PRIVILEGES)) return true;
  return router.createUrlTree([auth.hasPrivilege(WEAR_HANDOUT_PRIVILEGE) ? '/wear/handout' : '/']);
};

@Component({
  selector: 'app-wear-overview',
  imports: [Button, RouterLink, TranslatePipe, WearTypesComponent],
  templateUrl: './wear-overview.html',
  styleUrl: './wear-overview.scss',
})
export class WearOverviewComponent {
  private readonly auth = inject(AuthService);

  public readonly maySeeCatalog = computed(() => this.auth.hasPrivilege('wear_view', 'wear_edit'));
  public readonly mayHandOut = computed(() => this.auth.hasPrivilege(WEAR_HANDOUT_PRIVILEGE));
  public readonly orderLinks = computed(() =>
    WEAR_ORDER_LINKS.filter(link => this.auth.hasPrivilege(...link.privileges)),
  );
  private readonly chosenSection = signal<'catalog' | 'orders' | null>(null);
  public readonly section = computed(() => this.chosenSection() ?? (this.maySeeCatalog() ? 'catalog' : 'orders'));

  public show(section: 'catalog' | 'orders'): void {
    this.chosenSection.set(section);
  }
}
