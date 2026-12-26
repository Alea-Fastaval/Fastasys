import { DOCUMENT } from '@angular/common';
import { inject, isDevMode } from '@angular/core';
import type { Routes } from '@angular/router';
import { canOpenSignupPreview } from './signup-preview-access';

// The normal route file does not depend on this replacement or its lazy component.
export const signupPreviewRoutes: Routes = [
  {
    path: 'internal/payment-preview',
    canMatch: [() => canOpenSignupPreview(true, isDevMode(), inject(DOCUMENT).location.hostname)],
    loadComponent: () => import('../public-payment/public-payment').then(module => module.PublicPaymentComponent),
    data: { paymentDesignPreview: true, standalonePage: true },
  },
  {
    path: 'internal/signup-preview',
    canMatch: [() => canOpenSignupPreview(true, isDevMode(), inject(DOCUMENT).location.hostname)],
    loadComponent: () => import('./signup-preview').then(module => module.SignupPreviewComponent),
  },
];
