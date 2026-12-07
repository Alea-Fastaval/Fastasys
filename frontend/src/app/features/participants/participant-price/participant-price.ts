import { Component, Input, inject } from '@angular/core';
import { ParticipantPrice } from '@shared/types';
import { Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { SupportedLang, TranslationService } from '@shared/services';

// An amount without "DKK": whole kroner as "450" or "-150", and øre only when there are any, after the language's
// decimal separator: "45,50" in Danish, "45.50" in English. No thousands separator, like Infosys. Infosys had whole
// kroner only; main's food prices may have øre (agreed 2026-12-05). The amount is rounded to øre first, so sums of
// amounts with øre show no floating-point noise.
export function amountText(amount: number, lang: SupportedLang = 'da'): string {
  const ore = Math.round(amount * 100);
  const sign = ore < 0 ? '-' : '';
  const kroner = Math.floor(Math.abs(ore) / 100);
  const rest = Math.abs(ore) % 100;
  const decimals = rest === 0 ? '' : `${lang === 'da' ? ',' : '.'}${rest.toString().padStart(2, '0')}`;
  return `${sign}${kroner}${decimals}`;
}

// An amount followed by "DKK", e.g. "450 DKK", "-150 DKK" or "45,50 DKK". Infosys wrote "450,-"; changed on
// 2026-11-21 after a PR review. The Wear box and the ticket and wear pages use it too.
export function priceText(amount: number, lang: SupportedLang = 'da'): string {
  return `${amountText(amount, lang)} DKK`;
}

// The lines of the box that Infosys works out in the template (visdeltager.phtml) instead of in Deltagere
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

// The Pris breakdown box of the Infosys participant page (visdeltager.phtml, #prisbreakdown): the price from the
// signup, what the participant's tickets, food, wear, activities and the like cost, what they have paid, and the
// difference both for the signup and at check-in. Unlike the other boxes, Infosys shows it to its Read-only roles.
// The API works out the amounts and the totals (see ParticipantPriceDto in ParticipantsController); this box shows
// them as they are. "Oprindelig pris fra tilmelding" is left out while the API sends null for it: the participant never
// confirmed a signup (Infosys showed 0).
@Component({
  selector: 'app-participant-price',
  imports: [Card, TranslatePipe],
  templateUrl: './participant-price.html',
  styleUrl: './participant-price.scss',
})
export class ParticipantPriceComponent {
  private readonly translation = inject(TranslationService);

  // Decorator inputs, like Card's: the unit tests run Angular in JIT mode, which doesn't know signal inputs
  @Input({ required: true }) public price!: ParticipantPrice;
  // "Forudbetalt", which the box shows and subtracts
  @Input({ required: true }) public amountPaid = 0;

  // An amount in the user's language
  public priceText(amount: number): string {
    return priceText(amount, this.translation.currentLang());
  }

  public differences(price: ParticipantPrice): PriceDifferences {
    return priceDifferences(price, this.amountPaid);
  }

  // Infosys writes both amounts into the label: "Difference ved check-ind (905 - 450):"
  public checkInLabelParams(price: ParticipantPrice): Record<string, string> {
    const lang = this.translation.currentLang();
    return { total: amountText(price.checkInTotal, lang), paid: amountText(this.amountPaid, lang) };
  }
}
