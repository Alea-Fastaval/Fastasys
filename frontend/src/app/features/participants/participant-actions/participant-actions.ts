import { Button } from '@shared/components';
import { Component, EventEmitter, Input, Output, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { CheckInResult, Participant, ParticipantCheckInDto } from '@shared/types';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { priceText } from '../participant-price/participant-price';

// One of the buttons at the top of the Infosys participant page
export type ParticipantAction =
  'printCharacterSheet' | 'checkIn' | 'checkInAndPrint' | 'sendSignupEmail' | 'registerBankTransfer' | 'paymentMode';

// The buttons that work; the others are shown disabled until they are ported
const PORTED_ACTIONS: readonly ParticipantAction[] = ['checkIn'];

// The reasons the API refuses a check-in (CheckInController), as the check-in page's "Fejl: ..." texts
const CHECK_IN_ERROR_KEYS: Record<string, string> = {
  notFound: 'notFound',
  alreadyCheckedIn: 'alreadyCheckedIn',
  annulled: 'annulled',
};

// What the participant owes (or, when negative, gets back) if they are checked in now: Infosys's "Difference ved
// check-ind" (td.real-difference). The API settles whole kroner, rounding the total half away from zero, so the page
// does the same. Before check-in, AmountPaid is what the participant has paid.
export function checkInDifference(p: Participant): number {
  const total = p.price.checkInTotal;
  return Math.sign(total) * Math.round(Math.abs(total)) - p.amountPaid;
}

// The buttons Infosys shows above the participant page (visdeltager.phtml, .prev-next-buttons), in its order. "Vis
// forrige" and "Vis næste" are in the page header. Who sees what:
// - Print spillerseddel, Send tilmeldings email and Betalings mode: everyone who can open the page in Infosys; Send
//   tilmeldings email is shown to participant editors only here, since Infosys's Read-only role can't use it.
// - Check in and Check in & print: Infosys's Infonaut and Admin roles, when the participant isn't checked in and isn't
//   annulled. Here participant editors, who get the participant's details (agreed 2026-11-11). The check-in privilege
//   (the Infonaut role) uses the Check-in page.
// - Registrer bankoverførsel: in Betalings mode only. Shown here so it isn't forgotten; it moves into Betalings mode
//   when that is ported.
export function participantActions(p: Participant): ParticipantAction[] {
  const actions: ParticipantAction[] = ['printCharacterSheet'];
  if (p.details && p.details.checkedInAt === null && !p.details.isAnnulled) {
    actions.push('checkIn', 'checkInAndPrint');
  }
  if (p.canEdit) {
    actions.push('sendSignupEmail', 'registerBankTransfer');
  }
  actions.push('paymentMode');
  return actions;
}

// The buttons at the top of the Infosys participant page. Only Check in is ported; the others are shown disabled with
// "Ikke flyttet til Fastasys endnu."
//
// Check in (ported 2026-12-08; ParticipantController::checkinAjax "mark-checkedin", ParticipantModel::markCheckedin,
// participant.js checkIn):
// - When the participant owes or gets money back (checkInDifference isn't 0), the page asks first: "Deltageren har et
//   udestående med Fastaval." with "Deltageren skal betale {x} ekstra" or "Deltageren skal have {x} tilbage", and
//   "Marker betalt og fortsæt" / "Fortryd". Fortryd doesn't check in. Continuing checks in and has the API append
//   "Deltageren har betalt {x} ved checkin {date}" to the Økonomi-note.
// - The API refuses a participant who is already checked in or annulled, works the balance out itself and writes the
//   note in the same save (Infosys did both from the page). See CheckInController.
// - The page then shows "Checkin gennemført" (or "Kunne ikke tjekke deltageren ind." with the reason) and reloads the
//   participant, which fills Checked in and Afregnet ved check-in and hides the check-in buttons.
// - Infosys also asks participant/has-vouchers first but ignores the answer, and markCheckedin's voucher message uses
//   an undefined $vouchers, so it never shows. Neither is ported.
//
// How to port the others:
//
// Print spillerseddel (also the "Spillerseddel" link in the Personlig info box): opens Infosys deltager/spillersedler/
// {id} (ParticipantController::spillerSedler, displayCharacterSheet.phtml with printsheet.phtml) in a new tab: a
// printable sheet with the participant's schedule and an EAN-8 barcode. It takes a range of ids ("12-14") too.
//
// Check in & print: Check in, then opens the Spillerseddel in a new tab. Stays disabled until Print spillerseddel is
// ported (agreed 2026-12-08).
//
// Send tilmeldings email (ParticipantController::sendSignupEmail): sends the participant the signup confirmation
// again (participant/sendsignupemail.phtml, or sendsignupemailen.phtml for participants who don't speak Danish), with
// their wear, activity wishes and hero force signups and the pay-by date. Infosys does it on a GET opened in a new tab
// that answers "Email sent" whether or not the mail went out; make it a POST and report failures.
//
// Registrer bankoverførsel (ParticipantController::registerBankTransfer, ParticipantModel::registerBankTransfer): a
// dialog with Dato (today), ID (the transfer's id), Beløb (the signup's original price), Gebyr (the bank transfer fee
// ticket, ticked) and Total, and "Opdatér". It adds the fee ticket to the participant, adds Total to AmountPaid and
// appends "Bank transfer of {total}DKK transferred on {date} with ID: {id}" to the Økonomi-note. Infosys takes the
// total from the page; work it out on the server.
//
// Betalings mode / Normal mode (?payment_edit=true): the same page for registering payments. It hides the lower part
// of Personlig info, the boxes next to it except Pris breakdown, and the boxes below the notes; it keeps the notes and
// shows Registrer bankoverførsel. The quick search keeps the mode.
@Component({
  selector: 'app-participant-actions',
  imports: [Button, TranslatePipe],
  templateUrl: './participant-actions.html',
  styleUrl: './participant-actions.scss',
})
export class ParticipantActionsComponent {
  private readonly http = inject(HttpClient);
  private readonly translation = inject(TranslationService);

  // A decorator input, like Card's: the unit tests run Angular in JIT mode, which doesn't know signal inputs
  @Input({ required: true }) public participant!: Participant;
  // After a check-in, so the page loads the participant again
  @Output() public readonly checkedIn = new EventEmitter<void>();

  public readonly busy = signal(false);
  // While the page asks whether the outstanding amount was paid: the amount (negative when the participant gets money
  // back)
  public readonly outstanding = signal<number | null>(null);
  public readonly message = signal<{ type: 'success' | 'error'; text: string } | null>(null);

  public actions(): ParticipantAction[] {
    return participantActions(this.participant);
  }

  public isPorted(action: ParticipantAction): boolean {
    return PORTED_ACTIONS.includes(action);
  }

  public run(action: ParticipantAction): void {
    if (action === 'checkIn') this.startCheckIn();
  }

  // "Deltageren skal betale 150 DKK ekstra" / "Deltageren skal have 150 DKK tilbage"
  public outstandingText(amount: number): string {
    const lang = this.translation.currentLang();
    return amount > 0
      ? this.translation.translate('participants.checkIn.pay', { amount: priceText(amount, lang) })
      : this.translation.translate('participants.checkIn.refund', { amount: priceText(-amount, lang) });
  }

  // "Check in": asks first when the participant owes or gets money back
  public startCheckIn(): void {
    if (this.busy() || this.outstanding() !== null) return;
    this.message.set(null);
    const difference = checkInDifference(this.participant);
    if (difference !== 0) {
      this.outstanding.set(difference);
      return;
    }
    this.checkIn(false);
  }

  // "Marker betalt og fortsæt"
  public markPaid(): void {
    if (this.busy()) return;
    this.outstanding.set(null);
    this.checkIn(true);
  }

  // "Fortryd": no check-in
  public cancelCheckIn(): void {
    this.outstanding.set(null);
  }

  private checkIn(addPaymentNote: boolean): void {
    this.busy.set(true);
    const dto: ParticipantCheckInDto = { addPaymentNote };
    this.http.post<CheckInResult>(`/api/participants/${this.participant.id}/check-in`, dto).subscribe({
      next: () => {
        this.busy.set(false);
        this.message.set({ type: 'success', text: this.translation.translate('participants.checkIn.done') });
        this.checkedIn.emit();
      },
      error: (err: HttpErrorResponse) => {
        this.busy.set(false);
        const key = CHECK_IN_ERROR_KEYS[err.error?.reason] ?? 'unknown';
        const reason = `${this.translation.translate('checkIn.error')} ${this.translation.translate(
          `checkIn.errors.${key}`,
          { id: String(err.error?.participantId ?? this.participant.id) },
        )}`;
        this.message.set({
          type: 'error',
          text: `${this.translation.translate('participants.checkIn.failed')} ${reason}`,
        });
      },
    });
  }
}
