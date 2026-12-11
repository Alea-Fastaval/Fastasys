import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  ParticipantSignupApi,
  type SignupCredentials,
  type SignupDraft,
  type SignupLanguage,
  type SignupPrefill,
  type SignupReceipt,
  type SignupResult,
} from './participant-signup-api';

export type SignupSessionState =
  | { kind: 'draft' }
  | { kind: 'loading' }
  | { kind: 'loaded'; prefill: SignupPrefill }
  | { kind: 'load-rejected'; prefill: SignupPrefill }
  | { kind: 'reviewing' }
  | { kind: 'reviewed'; result: SignupResult }
  | { kind: 'review-rejected'; result: SignupResult }
  | { kind: 'confirming' }
  | { kind: 'confirmed'; receipt: SignupReceipt }
  | { kind: 'confirm-rejected'; result: SignupResult }
  | { kind: 'already-confirmed'; result: SignupResult }
  | { kind: 'request-failed'; operation: 'load' | 'submit' }
  | { kind: 'confirmation-unknown' };

/**
 * Provide at the signup page, not at application scope. Credentials and the one-use token stay in memory, not browser
 * storage. Form changes must call invalidateReview before showing a new total or allowing confirmation.
 */
@Injectable()
export class ParticipantSignupSession {
  private readonly api = inject(ParticipantSignupApi);
  private readonly stateSignal = signal<SignupSessionState>({ kind: 'draft' });
  readonly state = this.stateSignal.asReadonly();

  private credentials?: SignupCredentials;
  private token?: string;
  private revision = 0;
  private readonly destroyRef = inject(DestroyRef);

  public load(id: number | string, password: string): void {
    if (this.busy() || this.isTerminal()) return;
    this.credentials = undefined;
    this.token = undefined;
    const revision = ++this.revision;
    this.stateSignal.set({ kind: 'loading' });
    this.api
      .load(id, password)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: prefill => {
          if (revision !== this.revision) return;
          if (prefill.id === null || prefill.errors.length) {
            this.stateSignal.set({ kind: 'load-rejected', prefill });
            return;
          }
          this.credentials = { id: prefill.id, password };
          this.stateSignal.set({ kind: 'loaded', prefill });
        },
        error: () => {
          if (revision === this.revision) this.stateSignal.set({ kind: 'request-failed', operation: 'load' });
        },
      });
  }

  public review(signup: SignupDraft, language: SignupLanguage): void {
    if (this.busy() || this.isTerminal() || this.failedIdentityChange()) return;
    this.token = undefined;
    const revision = ++this.revision;
    this.stateSignal.set({ kind: 'reviewing' });
    this.api
      .submit(structuredClone(signup), language, this.credentials)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ result, token }) => {
          if (revision !== this.revision) return;
          if (token && Object.keys(result.errors).length === 0) {
            this.token = token;
            this.stateSignal.set({ kind: 'reviewed', result });
          } else {
            this.stateSignal.set({ kind: 'review-rejected', result });
          }
        },
        error: () => {
          if (revision === this.revision) this.stateSignal.set({ kind: 'request-failed', operation: 'submit' });
        },
      });
  }

  public invalidateReview(): void {
    if (
      this.state().kind === 'confirming' ||
      this.state().kind === 'loading' ||
      this.isTerminal() ||
      this.failedIdentityChange()
    )
      return;
    this.token = undefined;
    this.revision++;
    this.stateSignal.set({ kind: 'draft' });
  }

  public confirm(): void {
    if (this.state().kind !== 'reviewed' || !this.token) return;
    const token = this.token;
    this.token = undefined;
    this.stateSignal.set({ kind: 'confirming' });
    this.api
      .confirm(token, this.credentials)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: receipt => {
          if (receipt.info && Object.keys(receipt.result.errors).length === 0) {
            this.credentials = undefined;
            this.stateSignal.set({ kind: 'confirmed', receipt });
          } else {
            const wasConfirmed = receipt.result.errors['confirm']?.some(issue => issue.type === 'already_confirmed');
            this.stateSignal.set({
              kind: wasConfirmed ? 'already-confirmed' : 'confirm-rejected',
              result: receipt.result,
            });
          }
        },
        // A missing response does not imply the server failed to commit. Do not retry or create a fresh signup
        // automatically: the UI has to explain the uncertainty and offer a deliberate recovery path.
        error: () => this.stateSignal.set({ kind: 'confirmation-unknown' }),
      });
  }

  public startNew(): void {
    if (this.state().kind === 'confirming') return;
    this.credentials = undefined;
    this.token = undefined;
    this.revision++;
    this.stateSignal.set({ kind: 'draft' });
  }

  private failedIdentityChange(): boolean {
    const state = this.state();
    return state.kind === 'load-rejected' || (state.kind === 'request-failed' && state.operation === 'load');
  }

  private busy(): boolean {
    const kind = this.state().kind;
    return kind === 'loading' || kind === 'reviewing' || kind === 'confirming';
  }

  private isTerminal(): boolean {
    const kind = this.state().kind;
    return kind === 'confirmed' || kind === 'already-confirmed' || kind === 'confirmation-unknown';
  }
}
