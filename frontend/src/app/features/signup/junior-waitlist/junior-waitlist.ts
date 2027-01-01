import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Button, Card, Modal, Notifications } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { priceText } from '@features/payments/public-api';
import {
  JuniorOfferRequest,
  JuniorWaitlistApi,
  JuniorWaitlistEntry,
  JuniorWaitlistOverview,
} from './junior-waitlist-api';

@Component({
  selector: 'app-junior-waitlist',
  imports: [Button, Card, Modal, TranslatePipe],
  templateUrl: './junior-waitlist.html',
  styleUrl: './junior-waitlist.scss',
})
export class JuniorWaitlistComponent implements OnInit {
  private readonly api = inject(JuniorWaitlistApi);
  private readonly translation = inject(TranslationService);
  private readonly notifications = inject(Notifications);
  protected readonly overview = signal<JuniorWaitlistOverview | null>(null);
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly selection = signal<{ entry: JuniorWaitlistEntry; review: JuniorOfferRequest } | null>(null);

  public ngOnInit(): void {
    this.load();
  }

  public load(): void {
    if (this.busy() || this.loading()) return;
    this.loading.set(true);
    this.overview.set(null);
    this.loadError.set(null);
    this.api.list().subscribe({
      next: result => {
        this.overview.set(result);
        this.loading.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.loading.set(false);
        this.loadError.set(error.status === 403 ? 'juniorWaitlist.forbidden' : 'juniorWaitlist.loadFailed');
      },
    });
  }

  protected money(amount: number): string {
    return priceText(amount, this.translation.currentLang());
  }

  protected remaining(entry: JuniorWaitlistEntry): number {
    return Math.max(0, (entry.offerTotal ?? 0) - entry.paid);
  }

  protected canOffer(entry: JuniorWaitlistEntry): boolean {
    const overview = this.overview();
    return (
      !!overview &&
      !overview.unavailableReason &&
      overview.acceptedTicketId !== null &&
      !entry.unavailableReason &&
      entry.submissionId !== null &&
      entry.offerTotal !== null &&
      !this.busy() &&
      !this.loading()
    );
  }

  protected select(entry: JuniorWaitlistEntry): void {
    const overview = this.overview();
    if (
      !this.canOffer(entry) ||
      overview?.acceptedTicketId == null ||
      entry.submissionId == null ||
      entry.offerTotal == null
    )
      return;
    // Freeze the values the organizer actually reviewed, so a newer quote cannot be silently confirmed.
    this.selection.set({
      entry,
      review: {
        expectedSubmissionId: entry.submissionId,
        expectedUpdatedAt: entry.updatedAt,
        expectedReserveTicketId: entry.reserveTicketId,
        expectedAcceptedTicketId: overview.acceptedTicketId,
        expectedTotal: entry.offerTotal,
        expectedPaid: entry.paid,
      },
    });
  }

  protected cancel(): void {
    if (!this.busy()) this.selection.set(null);
  }

  protected offer(): void {
    const selection = this.selection();
    if (!selection || this.busy()) return;
    this.busy.set(true);
    this.api.offer(selection.entry.participantId, selection.review).subscribe({
      next: () => {
        this.busy.set(false);
        this.selection.set(null);
        this.notifications.success(this.translation.translate('juniorWaitlist.queued'));
        this.load();
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.selection.set(null);
        this.notifications.error(
          this.translation.translate(
            error.status === 403 ? 'juniorWaitlist.forbidden' : this.reasonKey(this.errorReason(error)),
          ),
        );
        // Refresh after all failures, including an uncertain response. Never repeat the offer automatically.
        this.load();
      },
    });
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
      case 'notWaiting':
      case 'notFound':
      case 'changed':
        return 'juniorWaitlist.changed';
      default:
        return 'juniorWaitlist.failed';
    }
  }
}
