import { Component, input, inject } from '@angular/core';
import { ParticipantWearOrder } from '@shared/types';
import { Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { priceText } from '@features/payments/public-api';
import { SupportedLang, TranslationService } from '@shared/services';

// What the previous system shows for one order, without its "Udleveret"/"Ikke udleveret":
// "2 stk. T-shirt-Sort, str. L — 300 DKK (150 DKK)". The previous system wrote the amounts as "300,- (150,-)" (changed on
// 2026-11-21, like the Pris box) and has a stray space before ", str."; it is left out.
export function wearOrderText(
  order: ParticipantWearOrder,
  pieces: string,
  size: string,
  lang: SupportedLang = 'da',
): string {
  const sizeText = order.size ? `, ${size} ${order.size}` : '';
  return `${order.amount} ${pieces} ${order.name}${sizeText} — ${priceText(order.unitPrice * order.amount, lang)} (${priceText(order.unitPrice, lang)})`;
}

// The Wear box of the previous system participant page (visdeltager.phtml, #wear_info): one line per order with the amount,
// name, size, price and whether it has been handed out. The previous system's "Ret/slet" link goes to its Indgang/Mad/Wear edit
// page (deltager/updatemadwear), here /participants/:id/entrance-food-wear, shown to users who may change a
// participant's wear.
@Component({
  selector: 'app-participant-wear',
  imports: [Button, Card, TranslatePipe],
  templateUrl: './participant-wear.html',
  styleUrl: './participant-wear.scss',
})
export class ParticipantWearComponent {
  public readonly orders = input.required<ParticipantWearOrder[]>();
  public readonly participantId = input.required<number>();
  public readonly canEdit = input(false);
  private readonly translation = inject(TranslationService);
  public wearOrderText(order: ParticipantWearOrder, pieces: string, size: string): string {
    return wearOrderText(order, pieces, size, this.translation.currentLang());
  }
}
