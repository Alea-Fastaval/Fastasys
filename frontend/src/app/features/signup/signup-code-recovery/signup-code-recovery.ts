import { Location } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Card, Select, SelectChoice } from '@shared/components';
import { ButtonControl } from '@shared/components/button/button-control';
import { TranslationService } from '@shared/services';

@Component({
  selector: 'app-signup-code-recovery',
  imports: [ButtonControl, Card, Select, SelectChoice, RouterLink],
  templateUrl: './signup-code-recovery.html',
  styleUrl: './signup-code-recovery.scss',
})
export class SignupCodeRecoveryComponent {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly location = inject(Location);
  private readonly translation = inject(TranslationService);
  private token: string | null = null;
  protected readonly lang = this.translation.currentLang;
  protected readonly hasLink = signal(false);
  protected readonly id = signal('');
  protected readonly email = signal('');
  protected readonly busy = signal(false);
  protected readonly sent = signal(false);
  protected readonly failure = signal<'request' | 'redeem' | 'throttled' | null>(null);
  protected readonly result = signal<{ participantId: number; code: string } | null>(null);
  protected readonly canRequest = computed(
    () =>
      /^[1-9]\d{0,9}$/.test(this.id()) &&
      Number(this.id()) <= 2147483647 &&
      this.email().trim().length > 0 &&
      this.email().length <= 512 &&
      !this.busy(),
  );

  constructor() {
    const fragment = this.route.snapshot.fragment;
    if (fragment !== null) {
      // The token never becomes a query parameter or a referrer. Removal precedes any POST.
      const value = new URLSearchParams(fragment).get('token');
      this.token = value && /^[A-Fa-f0-9]{64}$/.test(value) ? value : null;
      this.location.replaceState('/signup/recovery');
      this.hasLink.set(true);
      if (!this.token) this.failure.set('redeem');
    }
    this.destroyRef.onDestroy(() => {
      this.token = null;
      this.result.set(null);
    });
  }

  protected copy(da: string, en: string): string {
    return this.lang() === 'da' ? da : en;
  }

  protected changeLanguage(value: string): void {
    if (value === 'da' || value === 'en') this.translation.setLanguage(value);
  }

  protected request(event: Event): void {
    event.preventDefault();
    if (!this.canRequest()) return;
    this.busy.set(true);
    this.failure.set(null);
    this.http
      .post('/api/signup/code-recovery/request', { participantId: Number(this.id()), email: this.email().trim() })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.sent.set(true);
          this.id.set('');
          this.email.set('');
          this.busy.set(false);
        },
        error: (error: HttpErrorResponse) => {
          this.failure.set(error.status === 429 ? 'throttled' : 'request');
          this.busy.set(false);
        },
      });
  }

  protected redeem(): void {
    if (!this.token || this.busy() || this.result()) return;
    this.busy.set(true);
    this.failure.set(null);
    const token = this.token;
    // Do not automatically retry an ambiguous reset. The original code might already be rotated.
    this.token = null;
    this.http
      .post<{ participantId: number; code: string }>('/api/signup/code-recovery/redeem', { token })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          this.busy.set(false);
          this.result.set(result);
        },
        error: () => {
          this.busy.set(false);
          this.failure.set('redeem');
        },
      });
  }

  protected startAgain(): void {
    this.token = null;
    this.result.set(null);
    this.hasLink.set(false);
    this.failure.set(null);
    this.sent.set(false);
  }
}
