import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from '@shared/services';
import { catchError, map, of } from 'rxjs';

export const authGuard: CanActivateFn = (_route, state) => {
  const authService = inject(AuthService);
  const router = inject(Router);
  const http = inject(HttpClient);
  const login = router.createUrlTree(['/login'], { queryParams: state.url === '/' ? {} : { returnUrl: state.url } });

  if (!authService.hasUnexpiredToken()) return login;

  const token = authService.getToken();
  return http.get('/api/auth/me', { cache: 'no-store' }).pipe(
    map(() => authService.hasUnexpiredToken() || login),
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
      return of(authService.hasUnexpiredToken() || login);
    }),
  );
};
