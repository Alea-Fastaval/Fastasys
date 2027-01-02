import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { type Subscription, switchMap, timer } from 'rxjs';
import {
  ParticipantSignupApi,
  type SignupCredentials,
  type SignupDraft,
  type SignupLanguage,
  type SignupPrefill,
  type SignupReceipt,
  type SignupResult,
  type StaffTestEmailStatus,
} from './participant-signup-api';

export const signupQuoteDebounceMs = 650;

export type SignupEstimate =
  | { kind: 'hidden' | 'pending' | 'incomplete' | 'unavailable' | 'expired' }
  | { kind: 'priced'; total: number; paid: number };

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
  private readonly estimateSignal = signal<SignupEstimate>({ kind: 'hidden' });
  readonly estimate = this.estimateSignal.asReadonly();
  private readonly bookmarkActiveSignal = signal(false);
  readonly bookmarkActive = this.bookmarkActiveSignal.asReadonly();
  private readonly refreshSignal = signal<'idle' | 'pending' | 'success' | 'failed'>('idle');
  readonly refreshStatus = this.refreshSignal.asReadonly();
  private bookmarkBearer?: string;

  private credentials?: SignupCredentials;
  private token?: string;
  private staffReview?: { signup: SignupDraft; language: SignupLanguage };
  private quoteAccess?: string;
  private quoteRequest?: Subscription;
  private revision = 0;
  private readonly destroyRef = inject(DestroyRef);

  public load(id: number | string, password: string): void {
    if (this.busy() || this.isTerminal()) return;
    this.credentials = undefined;
    this.bookmarkBearer = undefined;
    this.bookmarkActiveSignal.set(false);
    this.refreshSignal.set('idle');
    this.quoteAccess = undefined;
    this.clearQuote();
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
          const { quoteAccess, ...payload } = prefill;
          this.quoteAccess = quoteAccess;
          this.stateSignal.set({ kind: 'loaded', prefill: payload });
        },
        error: () => {
          if (revision === this.revision) this.stateSignal.set({ kind: 'request-failed', operation: 'load' });
        },
      });
  }

  public loadBookmark(bearer: string): void {
    if (this.busy() || this.isTerminal()) return;
    this.credentials = undefined;
    this.bookmarkBearer = undefined;
    this.bookmarkActiveSignal.set(false);
    this.refreshSignal.set('idle');
    this.quoteAccess = undefined;
    this.clearQuote();
    this.token = undefined;
    const revision = ++this.revision;
    this.stateSignal.set({ kind: 'loading' });
    this.api
      .loadBookmark(bearer)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ prefill, accessSession }) => {
          if (revision !== this.revision) return;
          if (prefill.id === null || prefill.errors.length) {
            this.stateSignal.set({ kind: 'load-rejected', prefill });
            return;
          }
          this.credentials = { id: prefill.id, accessSession };
          this.bookmarkBearer = bearer;
          this.bookmarkActiveSignal.set(true);
          const { quoteAccess, ...payload } = prefill;
          this.quoteAccess = quoteAccess;
          this.stateSignal.set({ kind: 'loaded', prefill: payload });
        },
        error: (error: unknown) => {
          if (revision !== this.revision) return;
          if (error instanceof HttpErrorResponse && error.status >= 400 && error.status < 500) {
            this.stateSignal.set({
              kind: 'load-rejected',
              prefill: { id: null, signup: {}, warnings: [], errors: [{ type: 'access_unavailable' }] },
            });
          } else this.stateSignal.set({ kind: 'request-failed', operation: 'load' });
        },
      });
  }

  // Explicit refresh authenticates the same participant again without replacing any local form values.
  public refreshBookmark(): void {
    const bearer = this.bookmarkBearer;
    const id = this.credentials?.id;
    if (!bearer || !id || this.busy() || this.isTerminal()) return;
    this.refreshSignal.set('pending');
    this.clearQuote();
    this.quoteAccess = undefined;
    this.token = undefined;
    this.staffReview = undefined;
    const revision = ++this.revision;
    this.stateSignal.set({ kind: 'draft' });
    this.api
      .loadBookmark(bearer)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ prefill, accessSession }) => {
          if (revision !== this.revision) return;
          if (prefill.id !== id || prefill.errors.length) {
            this.refreshSignal.set('failed');
            return;
          }
          this.credentials = { id, accessSession };
          this.quoteAccess = prefill.quoteAccess;
          this.refreshSignal.set('success');
        },
        error: () => {
          if (revision === this.revision) this.refreshSignal.set('failed');
        },
      });
  }

  public quoteLater(signup: SignupDraft, language: SignupLanguage): void {
    this.clearQuote();
    if (this.busy() || this.isTerminal() || this.failedIdentityChange()) return;
    if (this.credentials && !this.quoteAccess) {
      this.estimateSignal.set({ kind: 'unavailable' });
      return;
    }

    const draft = structuredClone(signup);
    const quoteAccess = this.quoteAccess;
    this.estimateSignal.set({ kind: 'pending' });
    // Cancel both the debounce and any in-flight quote when a newer form revision arrives.
    this.quoteRequest = timer(signupQuoteDebounceMs)
      .pipe(
        switchMap(() => this.api.quote(draft, language, quoteAccess)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: quote => {
          if (!quote.state && typeof quote.total === 'number' && typeof quote.paid === 'number') {
            this.estimateSignal.set({ kind: 'priced', total: quote.total, paid: quote.paid });
          } else {
            const kind =
              quote.state === 'incomplete'
                ? 'incomplete'
                : quote.state === 'quote_access_expired'
                  ? 'expired'
                  : 'unavailable';
            this.estimateSignal.set({ kind });
          }
        },
        error: () => this.estimateSignal.set({ kind: 'unavailable' }),
      });
  }

  public clearQuote(): void {
    this.quoteRequest?.unsubscribe();
    this.quoteRequest = undefined;
    this.estimateSignal.set({ kind: 'hidden' });
  }

  public review(signup: SignupDraft, language: SignupLanguage): void {
    this.staffReview = undefined;
    if (this.busy() || this.isTerminal() || this.failedIdentityChange()) return;
    this.token = undefined;
    this.clearQuote();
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

  public reviewStaff(signup: SignupDraft, language: SignupLanguage): void {
    if (this.busy() || this.isTerminal()) return;
    this.token = undefined;
    this.staffReview = undefined;
    this.clearQuote();
    const revision = ++this.revision;
    const draft = structuredClone(signup);
    this.stateSignal.set({ kind: 'reviewing' });
    this.api
      .staffReview(draft, language)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          if (revision !== this.revision) return;
          if (Object.keys(result.errors).length === 0) {
            this.staffReview = { signup: draft, language };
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

  public confirmStaff(sendTestEmail = false): void {
    const current = this.state();
    const reviewed = this.staffReview;
    if (current.kind !== 'reviewed' || !reviewed || this.token) return;
    this.staffReview = undefined;
    const finish = (testEmailStatus?: StaffTestEmailStatus): void =>
      this.stateSignal.set({ kind: 'confirmed', receipt: { result: current.result, info: null, testEmailStatus } });
    // Staff never use the public submission or payment confirmation endpoint.
    if (!sendTestEmail) {
      finish();
      return;
    }

    this.stateSignal.set({ kind: 'confirming' });
    this.api
      .staffConfirmationEmail(reviewed.signup, reviewed.language, current.result.total, crypto.randomUUID())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => finish(result.status === 'sent' ? 'sent' : 'uncertain'),
        error: (error: unknown) => {
          if (!(error instanceof HttpErrorResponse) || error.status === 0 || error.status >= 500) {
            finish(
              error instanceof HttpErrorResponse && error.error?.reason === 'testDeliveryUnavailable'
                ? 'testDeliveryUnavailable'
                : 'uncertain',
            );
            return;
          }
          const reason: unknown = error.error?.reason;
          switch (reason) {
            case 'invalidStaffEmail':
            case 'reviewChanged':
            case 'templateNeedsReview':
            case 'testAlreadyAttempted':
              finish(reason);
              break;
            default:
              finish(error.status === 429 ? 'testAlreadyAttempted' : 'failed');
          }
        },
      });
  }

  public invalidateReview(): void {
    if (
      this.refreshStatus() === 'pending' ||
      this.state().kind === 'confirming' ||
      this.state().kind === 'loading' ||
      this.isTerminal() ||
      this.failedIdentityChange()
    )
      return;
    this.clearQuote();
    this.token = undefined;
    this.staffReview = undefined;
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
            this.quoteAccess = undefined;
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
    this.bookmarkBearer = undefined;
    this.bookmarkActiveSignal.set(false);
    this.refreshSignal.set('idle');
    this.quoteAccess = undefined;
    this.clearQuote();
    this.token = undefined;
    this.staffReview = undefined;
    this.revision++;
    this.stateSignal.set({ kind: 'draft' });
  }

  private failedIdentityChange(): boolean {
    const state = this.state();
    return state.kind === 'load-rejected' || (state.kind === 'request-failed' && state.operation === 'load');
  }

  private busy(): boolean {
    const kind = this.state().kind;
    return this.refreshStatus() === 'pending' || kind === 'loading' || kind === 'reviewing' || kind === 'confirming';
  }

  private isTerminal(): boolean {
    const kind = this.state().kind;
    return kind === 'confirmed' || kind === 'already-confirmed' || kind === 'confirmation-unknown';
  }
}
