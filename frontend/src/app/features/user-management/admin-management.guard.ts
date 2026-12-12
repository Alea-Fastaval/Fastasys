import { inject } from '@angular/core';
import { type CanActivateFn, Router } from '@angular/router';
import { AuthService } from '@shared/services';

export const adminManagementGuard: CanActivateFn = () =>
  inject(AuthService).currentUser()?.roles.includes('Admin') || inject(Router).createUrlTree(['/']);
