import { inject } from '@angular/core';
import type { CanMatchFn } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { ParticipantSignupApi } from './participant-signup-api';

// Missing/invalid status, a disabled release or closed calendar all select the closed route.
// The API separately enforces the release for every participant endpoint.
export const publicSignupGuard: CanMatchFn = () =>
  inject(ParticipantSignupApi)
    .status()
    .pipe(
      map(status => status?.publicSignupReleased === true && status.isSignupOpen === true),
      catchError(() => of(false)),
    );
