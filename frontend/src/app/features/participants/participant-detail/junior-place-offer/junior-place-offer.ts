import { Component, inject, input, output, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Button, Modal, Notifications } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { priceText } from '@features/payments/public-api';

interface OfferReview {
  participantId: number;
  submissionId: number | null;
  updatedAt: string;
  reserveTicketId: number | null;
  reserveTicketName: string | null;
  acceptedTicketId: number | null;
  acceptedTicketName: string | null;
  offerTotal: number | null;
  paid: number;
  occupied: number;
  places: number;
  unavailableReason: string | null;
}

@Component({
  selector: 'app-junior-place-offer',
  imports: [Button, Modal, TranslatePipe],
  templateUrl: './junior-place-offer.html',
  styles: [
    `
      .offer-amounts {
        display: grid;
        grid-template-columns: minmax(0, 1fr) auto;
        gap: 0.5rem 1rem;
      }
      .offer-amounts dd {
        margin: 0;
        text-align: right;
      }
      .ticket-change {
        overflow-wrap: anywhere;
      }
    `,
  ],
})
export class JuniorPlaceOfferComponent {
  private readonly http = inject(HttpClient);
  private readonly translation = inject(TranslationService);
  private readonly notifications = inject(Notifications);
  readonly participantId = input.required<number>();
  readonly participantName = input.required<string>();
  readonly withdraw = input(false);
  readonly changed = output();
  protected readonly review = signal<OfferReview | null>(null);
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);

  protected open(): void {
    if (this.busy() || this.loading()) return;
    this.loading.set(true);
    this.http.get<OfferReview>(this.url()).subscribe({
      next: result => {
        this.loading.set(false);
        this.review.set(result);
      },
      error: (error: HttpErrorResponse) => {
        this.loading.set(false);
        this.notifications.error(
          this.translation.translate(error.status === 403 ? 'juniorWaitlist.forbidden' : 'juniorWaitlist.loadFailed'),
        );
        this.changed.emit();
      },
    });
  }

  protected money(amount: number): string {
    return priceText(amount, this.translation.currentLang());
  }

  protected canOffer(value: OfferReview | null): boolean {
    return (
      !!value &&
      !value.unavailableReason &&
      value.submissionId !== null &&
      value.reserveTicketId !== null &&
      value.acceptedTicketId !== null &&
      value.offerTotal !== null
    );
  }

  protected cancel(): void {
    if (!this.busy()) this.review.set(null);
  }

  protected offer(): void {
    const value = this.review();
    if (!value || !this.canOffer(value) || this.busy()) return;
    this.busy.set(true);
    this.http
      .post(this.url(), {
        expectedSubmissionId: value.submissionId,
        expectedUpdatedAt: value.updatedAt,
        expectedReserveTicketId: value.reserveTicketId,
        expectedAcceptedTicketId: value.acceptedTicketId,
        expectedTotal: value.offerTotal,
        expectedPaid: value.paid,
      })
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.review.set(null);
          this.notifications.success(
            this.translation.translate(this.withdraw() ? 'juniorWaitlist.withdrawn' : 'juniorWaitlist.queued'),
          );
          this.changed.emit();
        },
        error: (error: HttpErrorResponse) => {
          this.busy.set(false);
          this.review.set(null);
          this.notifications.error(
            this.translation.translate(
              error.status === 403 ? 'juniorWaitlist.forbidden' : this.reasonKey(this.errorReason(error)),
            ),
          );
          this.changed.emit();
        },
      });
  }

  private url(): string {
    return `/api/participants/${this.participantId()}/junior-offer${this.withdraw() ? '/withdrawal' : ''}`;
  }

  private errorReason(error: HttpErrorResponse): string | null {
    const body: unknown = error.error;
    if (typeof body !== 'object' || body === null || !('reason' in body)) return null;
    return typeof body.reason === 'string' ? body.reason : null;
  }

  protected reasonKey(reason: string | null): string {
    switch (reason) {
      case 'full':
        return 'juniorWaitlist.full';
      case 'signupClosed':
        return 'juniorWaitlist.signupClosed';
      case 'configurationUnavailable':
        return 'juniorWaitlist.configurationUnavailable';
      case 'notEligible':
        return 'juniorWaitlist.notEligible';
      case 'deliveryUnavailable':
        return 'juniorWaitlist.deliveryUnavailable';
      case 'templateUnavailable':
        return 'juniorWaitlist.templateUnavailable';
      case 'reserveFull':
        return 'juniorWaitlist.reserveFull';
      case 'paymentPending':
        return 'juniorWaitlist.paymentPending';
      case 'paymentProcessing':
        return 'juniorWaitlist.paymentProcessing';
      case 'paymentHistory':
      case 'paymentReviewRequired':
        return 'juniorWaitlist.paymentReviewRequired';
      case 'offerMailUncertain':
        return 'juniorWaitlist.offerMailUncertain';
      case 'fulfilled':
        return 'juniorWaitlist.fulfilled';
      case 'offerChanged':
        return 'juniorWaitlist.offerChanged';
      case 'notOffered':
      case 'notWaiting':
      case 'notFound':
      case 'changed':
        return this.withdraw() ? 'juniorWaitlist.withdrawChanged' : 'juniorWaitlist.changed';
      default:
        return this.withdraw() ? 'juniorWaitlist.withdrawFailed' : 'juniorWaitlist.failed';
    }
  }
}
