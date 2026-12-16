import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from '@shared/services';
import { catchError, map, of } from 'rxjs';

interface SessionAccess {
  userId?: string | number;
  privileges?: string[];
}

export function requireAnyPrivilege(privileges: readonly string[]): CanActivateFn {
  return authenticatedWith(auth => auth.hasPrivilege(...privileges));
}

export function requireAllPrivileges(privileges: readonly string[]): CanActivateFn {
  return authenticatedWith(auth => privileges.every(privilege => auth.hasPrivilege(privilege)));
}

export const authGuard = authenticatedWith();

function authenticatedWith(permits?: (auth: AuthService) => boolean): CanActivateFn {
  return (_route, state) => {
    const authService = inject(AuthService);
    const router = inject(Router);
    const http = inject(HttpClient);
    const login = router.createUrlTree(['/login'], { queryParams: state.url === '/' ? {} : { returnUrl: state.url } });

    if (!authService.hasUnexpiredToken()) return login;

    const token = authService.getToken();
    const preview = authService.accessPreview?.();
    const destination = () => {
      if (!authService.hasUnexpiredToken()) return login;
      return !permits || permits(authService) || router.createUrlTree(['/']);
    };

    return http.get<SessionAccess>('/api/auth/me', { cache: 'no-store' }).pipe(
      map(({ userId, privileges }) => {
        if (
          userId != null &&
          Array.isArray(privileges) &&
          authService.getToken() === token &&
          authService.accessPreview?.() === preview
        ) {
          authService.syncSessionPrivileges(String(userId), privileges);
        }
        return destination();
      }),
      catchError((error: HttpErrorResponse) => {
        // A revoked or expired preview must not switch back to admin mid-navigation.
        if (error.status === 403 && authService.accessPreview?.()) {
          return of(router.createUrlTree(['/access-preview-ended']));
        }
        if ((error.status === 401 || error.status === 403) && authService.getToken() === token) {
          authService.logout();
          return of(login);
        }

        // An unavailable API cannot tell us whether the locally unexpired session was rejected.
        return of(destination());
      }),
    );
  };
}
