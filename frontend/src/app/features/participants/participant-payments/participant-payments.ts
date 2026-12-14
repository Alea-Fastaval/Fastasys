import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, OnChanges, signal, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Modal, Table, Button, Card, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { firstValueFrom } from 'rxjs';
import { formatConventionDateTime } from '../participant-format';

interface Entry {
  id: number;
  festivalYear: number;
  bookingDate: string;
  bankReference: string;
  amount: number;
  bankFee: number;
  note: string | null;
  recordedBy: number;
  recordedAt: string;
  reversedBy: number | null;
  reversedAt: string | null;
  reversalReason: string | null;
}

interface Register {
  amountPaid: number;
  festivalYear: number | null;
  canRecord: boolean;
  entries: Entry[];
}

interface BankPayment {
  bookingDate: string;
  bankReference: string;
  amount: number | null;
  bankFee: number | null;
  note: string;
}

export const PARTICIPANT_BANK_PAYMENT_PERMISSION = 'finance_participant_payment_manage';

@Component({
  selector: 'app-participant-payments',
  imports: [Modal, Table, Button, Card, Input, FormsModule, TranslatePipe],
  templateUrl: './participant-payments.html',
  styleUrl: './participant-payments.scss',
})
export class ParticipantPaymentsComponent implements OnChanges {
  private readonly http = inject(HttpClient);
  private readonly translation = inject(TranslationService);
  public readonly participantId = input.required<number>();
  public readonly updated = output<number>();
  protected readonly isOpen = signal(false);
  protected readonly busy = signal(false);
  protected readonly register = signal<Register | null>(null);
  protected readonly error = signal('');
  protected readonly saved = signal('');
  protected readonly formatDateTime = formatConventionDateTime;
  protected draft: BankPayment = this.blank();
  protected reversing: Entry | null = null;
  protected reason = '';
  private readonly formatter = computed(
    () =>
      new Intl.NumberFormat(this.translation.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        style: 'currency',
        currency: 'DKK',
      }),
  );

  public ngOnChanges(): void {
    // Reset payment details when switching directly to another participant.
    this.isOpen.set(false);
    this.busy.set(false);
    this.register.set(null);
    this.error.set('');
    this.saved.set('');
    this.draft = this.blank();
    this.reversing = null;
    this.reason = '';
  }

  protected toggle(): void {
    this.isOpen.update(value => !value);
    if (this.isOpen()) void this.load();
  }

  protected async load(): Promise<void> {
    await this.perform(async id => {
      const result = await firstValueFrom(this.http.get<Register>(this.path(id)));
      if (id === this.participantId()) this.register.set(result);
    });
  }

  protected async record(): Promise<void> {
    if (!this.register()?.canRecord || this.draft.amount === null || !Number.isInteger(this.draft.amount)) return;
    await this.perform(async id => {
      await firstValueFrom(this.http.post(this.path(id), { ...this.draft, bankFee: this.draft.bankFee ?? 0 }));
      if (id !== this.participantId()) return;
      this.saved.set('participantPayments.recorded');
      this.draft = this.blank();
      this.updated.emit(id);
      await this.refresh(id);
    });
  }

  protected beginReverse(entry: Entry): void {
    this.error.set('');
    this.saved.set('');
    this.reversing = entry;
    this.reason = '';
  }

  protected async reverse(): Promise<void> {
    const row = this.reversing;
    if (!row || !this.reason.trim()) return;
    await this.perform(async id => {
      await firstValueFrom(this.http.post(this.path(id) + '/' + row.id + '/reverse', { reason: this.reason }));
      if (id !== this.participantId()) return;
      this.reversing = null;
      this.reason = '';
      this.saved.set('participantPayments.reversed');
      this.updated.emit(id);
      await this.refresh(id);
    });
  }

  protected amount(value: number): string {
    return this.formatter().format(value);
  }

  private path(id: number): string {
    return '/api/participants/' + id + '/bank-payments';
  }
  private blank(): BankPayment {
    return { bookingDate: '', bankReference: '', amount: null, bankFee: null, note: '' };
  }

  private async refresh(id: number): Promise<void> {
    const register = await firstValueFrom(this.http.get<Register>(this.path(id)));
    if (id === this.participantId()) this.register.set(register);
  }

  private async perform(task: (id: number) => Promise<void>): Promise<void> {
    if (this.busy() || this.participantId() <= 0) return;
    const id = this.participantId();
    this.error.set('');
    this.busy.set(true);
    const participantId = this.participantId();
    try {
      await task(id);
    } catch (error) {
      if (id !== participantId) return;
      const specific = error instanceof HttpErrorResponse ? error.error?.reason : null;
      this.error.set(
        specific === 'duplicateBankReference'
          ? 'participantPayments.duplicate'
          : error instanceof HttpErrorResponse && error.status === 409
            ? 'participantPayments.conflict'
            : error instanceof HttpErrorResponse && error.status === 400
              ? 'participantPayments.invalid'
              : error instanceof HttpErrorResponse && error.status === 403
                ? 'participantPayments.denied'
                : 'participantPayments.failed',
      );
    } finally {
      if (id === participantId) this.busy.set(false);
    }
  }
}
