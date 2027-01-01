import { inject } from '@angular/core';
import type { CanMatchFn } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { ParticipantSignupApi } from './participant-signup-api';

// Missing/invalid status, disabled release or before opening selects closed. After the festival
// existing participants may still authenticate to read their signup, never submit edits.
// The API separately enforces the release for every participant endpoint.
export const publicSignupGuard: CanMatchFn = () =>
  inject(ParticipantSignupApi)
    .status()
    .pipe(
      map(
        status =>
          status?.publicSignupReleased === true && (status.isSignupOpen === true || status.isSignupFinished === true),
      ),
      catchError(() => of(false)),
    );
