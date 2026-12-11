import { inject } from '@angular/core';
import { Router, type CanActivateFn } from '@angular/router';
import { AuthService } from '@shared/services';

export const staffSignupPreviewGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege('signup_form_edit') || inject(Router).createUrlTree(['/']);

export function canOpenSignupPreview(enabled: boolean, devMode: boolean, hostname: string): boolean {
  return enabled && devMode && ['localhost', '127.0.0.1', '[::1]'].includes(hostname);
}
