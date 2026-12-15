import { Input } from '../../shared/components/input/input';
import { AfterViewInit, Component, inject, signal, viewChild } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { CheckInInputDto, CheckInResult, CheckInUndoResult } from '@shared/types';
import { Card, Button } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { priceText } from '../participants/participant-price/participant-price';

// One extra line under the message: what the participant owes or gets back, that they sleep at Fastaval, or that they
// are under 18. The previous system shows each in its own colour.
export interface CheckInNote {
  kind: 'money' | 'sleeps' | 'under18';
  text: string;
}

// What the "Resultat" box shows
export interface CheckInDeskResult {
  type: 'success' | 'error';
  text: string;
  notes: CheckInNote[];
}

// The refusals the API gives, by reason (CheckInController); each is "Fejl: ..." in the previous system
const ERROR_KEYS: Record<string, string> = {
  noInput: 'noId',
  notFound: 'notFound',
  alreadyCheckedIn: 'alreadyCheckedIn',
  annulled: 'annulled',
};

// The previous system participant/checkin ("Check-in", checkin.phtml and checkin_interface.js): type or scan a participant id and
// press "Check-in" (Enter does the same) to check the participant in; "Undo" checks them out again. The box shows the
// participant, what they owe or get back, and whether they sleep at Fastaval or are under 18, or the error. While a
// request runs, new scans are ignored. The previous system's sounds aren't ported (agreed 2026-12-08).
@Component({
  selector: 'app-check-in',
  imports: [Input, Button, FormsModule, Card, TranslatePipe],
  templateUrl: './check-in.html',
  styleUrl: './check-in.scss',
})
export class CheckInComponent implements AfterViewInit {
  private readonly http = inject(HttpClient);
  private readonly translation = inject(TranslationService);

  // Not named "userId": in the template a reference with that name would hide the property, so [(ngModel)] would
  // never fill it
  private readonly userIdInput = viewChild<Input>('userIdInput');

  public userId = '';
  public readonly busy = signal(false);
  public readonly result = signal<CheckInDeskResult | null>(null);
  public readonly showUndo = signal(false);
  // The id of the last participant checked in, for "Undo"
  private lastUser = '';

  public ngAfterViewInit(): void {
    this.focus();
  }

  // "Check-in"
  public checkIn(): void {
    if (this.busy()) return;

    this.lastUser = this.userId;
    this.userId = '';
    this.focus();

    if (this.lastUser === '') {
      this.showUndo.set(false);
      this.result.set(this.error('checkIn.errors.noInput'));
      return;
    }

    this.busy.set(true);
    const dto: CheckInInputDto = { input: this.lastUser };
    this.http.post<CheckInResult>('/api/check-in', dto).subscribe({
      next: result => {
        this.busy.set(false);
        this.showUndo.set(true);
        this.result.set({
          type: 'success',
          text: this.translation.translate('checkIn.checkedIn', {
            name: result.name,
            id: String(result.participantId),
          }),
          notes: this.notes(result),
        });
      },
      error: (err: HttpErrorResponse) => {
        this.busy.set(false);
        this.showUndo.set(false);
        const key = ERROR_KEYS[err.error?.reason] ?? 'unknown';
        this.result.set(this.error(`checkIn.errors.${key}`, { id: String(err.error?.participantId ?? '') }));
      },
    });
  }

  // "Undo"; the previous system shows the same error whatever went wrong
  public undo(): void {
    if (this.busy()) return;

    this.busy.set(true);
    this.showUndo.set(false);
    this.focus();
    const dto: CheckInInputDto = { input: this.lastUser };
    this.http.post<CheckInUndoResult>('/api/check-in/undo', dto).subscribe({
      next: result => {
        this.busy.set(false);
        this.result.set({
          type: 'success',
          text: this.translation.translate('checkIn.undone', { name: result.name, id: String(result.participantId) }),
          notes: [],
        });
      },
      error: () => {
        this.busy.set(false);
        this.result.set(this.error('checkIn.errors.undoFailed'));
      },
    });
  }

  // The previous system ParticipantModel::markCheckedin's messages, in its order
  private notes(result: CheckInResult): CheckInNote[] {
    const notes: CheckInNote[] = [];
    const amount = (value: number) => ({ amount: priceText(value, this.translation.currentLang()) });
    if (result.balance > 0) {
      notes.push({ kind: 'money', text: this.translation.translate('checkIn.owes', amount(result.balance)) });
    } else if (result.balance < 0) {
      notes.push({ kind: 'money', text: this.translation.translate('checkIn.refund', amount(-result.balance)) });
    }
    if (result.sleepsOnPremises) {
      notes.push({ kind: 'sleeps', text: this.translation.translate('checkIn.sleeps') });
    }
    if (result.isUnder18) {
      notes.push({ kind: 'under18', text: this.translation.translate('checkIn.under18') });
    }
    return notes;
  }

  private error(key: string, params?: Record<string, string>): CheckInDeskResult {
    return {
      type: 'error',
      text: `${this.translation.translate('checkIn.error')} ${this.translation.translate(key, params)}`,
      notes: [],
    };
  }

  private focus(): void {
    this.userIdInput()?.focus();
  }
}
