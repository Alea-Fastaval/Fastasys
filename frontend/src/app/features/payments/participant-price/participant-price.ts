import { Component, inject, input } from '@angular/core';
import { ParticipantPrice } from '@shared/types';
import { Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { SupportedLang, TranslationService } from '@shared/services';
import { formatDkk, formatDkkNumber } from '@shared/utils';

// A currency amount without its unit is used inside the check-in difference calculation label.
export function amountText(amount: number, lang: SupportedLang = 'da'): string {
  return formatDkkNumber(amount, lang);
}

// Legacy public export; use the shared locale-aware currency formatter.
export function priceText(amount: number, lang: SupportedLang = 'da'): string {
  return formatDkk(amount, lang);
}

// The lines of the box that the previous system works out in the template (visdeltager.phtml) instead of in Deltagere
export interface PriceDifferences {
  // "Difference for tilmelding": what is left to pay for the signup (negative when the participant paid too much)
  signup: number;
  // "Pris for ikke tildelte aktiviteter": activities signed up for but not given a seat on
  unassignedActivities: number;
  // "Difference ved check-ind": what is left to pay at check-in
  checkIn: number;
}

export function priceDifferences(price: ParticipantPrice, amountPaid: number): PriceDifferences {
  return {
    signup: price.signupTotal - amountPaid,
    unassignedActivities: price.signedUpActivities - price.assignedActivities,
    checkIn: price.checkInTotal - amountPaid,
  };
}

// The Pris breakdown box of the previous system participant page (visdeltager.phtml, #prisbreakdown): the price from the
// signup, what the participant's tickets, food, wear, activities and the like cost, what they have paid, and the
// difference both for the signup and at check-in. Unlike the other boxes, the previous system shows it to its Read-only roles.
// The API works out the amounts and the totals (see ParticipantPriceDto in ParticipantsController); this box shows
// them as they are. "Oprindelig pris fra tilmelding" is 0 for a participant who never confirmed a signup, as in the previous system.
@Component({
  selector: 'app-participant-price',
  imports: [Card, TranslatePipe],
  templateUrl: './participant-price.html',
  styleUrl: './participant-price.scss',
})
export class ParticipantPriceComponent {
  private readonly translation = inject(TranslationService);

  public readonly price = input.required<ParticipantPrice>();
  // "Forudbetalt", which the box shows and subtracts
  public readonly amountPaid = input.required<number>();

  // An amount in the user's language
  public priceText(amount: number): string {
    return priceText(amount, this.translation.currentLang());
  }

  public differences(price: ParticipantPrice): PriceDifferences {
    return priceDifferences(price, this.amountPaid());
  }

  // The previous system writes both amounts into the label: "Difference ved check-ind (905 - 450):"
  public checkInLabelParams(price: ParticipantPrice): Record<string, string> {
    const lang = this.translation.currentLang();
    return { total: amountText(price.checkInTotal, lang), paid: amountText(this.amountPaid(), lang) };
  }
}
