import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '@shared/services';
import { tap } from 'rxjs';

export const tokenInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.url.startsWith('/api/') || req.url === '/api/auth/login' || req.url.startsWith('/api/signup/')) {
    return next(req);
  }

  const authService = inject(AuthService);
  const token = authService.getToken();
  if (!token && !authService.isAuthenticated()) return next(req);

  const authorizedRequest = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  // The route guard handles redirects for its session check.
  if (req.url === '/api/auth/me') return next(authorizedRequest);

  const router = inject(Router);
  return next(authorizedRequest).pipe(
    tap({
      error: (error: unknown) => {
        // A late response from an earlier session must not sign out a newly logged-in user.
        if (
          error instanceof HttpErrorResponse &&
          error.status === 401 &&
          authService.isAuthenticated() &&
          authService.getToken() === token
        ) {
          authService.logout();
          void router.navigate(['/login'], { replaceUrl: true });
        }
      },
    }),
  );
};
