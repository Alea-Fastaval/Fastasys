import { Component, computed, inject } from '@angular/core';
import { type CanActivateFn, Router, RouterLink } from '@angular/router';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';
import { WEAR_HANDOUT_PRIVILEGE, WEAR_PRIVILEGES, WEAR_SECTIONS } from '../wear-links';

export const wearWorkspaceGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (auth.hasPrivilege(...WEAR_PRIVILEGES)) return true;
  return router.createUrlTree([auth.hasPrivilege(WEAR_HANDOUT_PRIVILEGE) ? '/wear/handout' : '/']);
};

@Component({
  selector: 'app-wear-overview',
  imports: [RouterLink, TranslatePipe],
  templateUrl: './wear-overview.html',
  styleUrl: './wear-overview.scss',
})
export class WearOverviewComponent {
  private readonly auth = inject(AuthService);

  public readonly sections = computed(() =>
    WEAR_SECTIONS.map(section => ({
      ...section,
      links: section.links.filter(link => this.auth.hasPrivilege(...link.privileges)),
    })).filter(section => section.links.length > 0),
  );
}
