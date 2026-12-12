import { Component, Input } from '@angular/core';
import { TranslatePipe } from '@shared/pipes';
import qrcode from 'qrcode-generator';

export interface ScenarioPrintBatch {
  codes: readonly string[];
  title: string;
  englishTitle: string;
  votingUrl: string;
  expires: string;
}

export function printBallotPages(codes: readonly string[]): readonly (readonly string[])[] {
  // Two rows leave room for both permitted 256-character titles and the QR without splitting a card.
  const cardsPerPage = 4;
  return Array.from({ length: Math.ceil(codes.length / cardsPerPage) }, (_, index) =>
    codes.slice(index * cardsPerPage, (index + 1) * cardsPerPage),
  );
}

export function ballotUrlQr(url: string): string {
  const qr = qrcode(0, 'M');
  qr.addData(url, 'Byte');
  qr.make();
  return qr.createDataURL(5, 20);
}

@Component({
  selector: 'app-scenario-ballot-print',
  imports: [TranslatePipe],
  templateUrl: './scenario-ballot-print.html',
  styleUrl: './scenario-ballot-print.scss',
})
export class ScenarioBallotPrint {
  protected pages: readonly (readonly string[])[] = [];
  protected qr = '';
  protected content: ScenarioPrintBatch | null = null;

  @Input({ required: true }) public set batch(value: ScenarioPrintBatch) {
    this.content = value;
    this.pages = printBallotPages(value.codes);
    // The QR contains only the shared public voting page, never the uniquely redeemable code.
    this.qr = ballotUrlQr(value.votingUrl);
  }
}
