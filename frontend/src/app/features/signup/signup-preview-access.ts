import { inject } from '@angular/core';
import { Router, type CanActivateFn } from '@angular/router';
import { AuthService } from '@shared/services';

export const staffSignupPreviewGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege('signup_form_edit') || inject(Router).createUrlTree(['/']);

export { canOpenDevelopmentPreview as canOpenSignupPreview } from '@shared/utils/development-preview';
