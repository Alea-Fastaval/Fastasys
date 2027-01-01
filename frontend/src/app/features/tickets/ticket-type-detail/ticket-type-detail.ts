import { TicketApi } from '../ticket-api';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { TicketType } from '@shared/types';
import { Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { priceText } from '@features/payments/public-api';
import { dayWithDate, hasAudience, hasOwnDay, translatedLongDay } from '../ticket-texts';

// The previous system indgang/entry/:id: (showtype.phtml): Id, Type, Pris and Start, with a "ret/slet" link. The previous system's heading
// was a description made from words in the name ("Indgang Alea Ung Partout"); the name is shown instead, and the fields
// that now say what the type is (agreed 2026-11-24) are listed too.
@Component({
  selector: 'app-ticket-type-detail',
  imports: [Button, Card, TranslatePipe],
  templateUrl: './ticket-type-detail.html',
  styleUrl: './ticket-type-detail.scss',
})
export class TicketTypeDetailComponent implements OnInit {
  private readonly ticketApi = inject(TicketApi);
  private readonly route = inject(ActivatedRoute);
  private readonly longDay = translatedLongDay(inject(TranslationService));

  public readonly mayEdit = inject(AuthService).hasPrivilege('entrance_edit');
  public readonly type = signal<TicketType | null>(null);
  public readonly notFound = signal(false);
  private readonly translation = inject(TranslationService);
  public priceText(amount: number): string {
    return priceText(amount, this.translation.currentLang());
  }
  public readonly hasOwnDay = hasOwnDay;
  public hasAudience(type: TicketType): boolean {
    return hasAudience(type.kind);
  }

  public ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    this.ticketApi.getType(String(id)).subscribe({
      next: type => this.type.set(type),
      error: () => this.notFound.set(true),
    });
  }

  // "Onsdag 24/03", like the form's "Dag"
  public dayText(day: string): string {
    return dayWithDate(day, this.longDay);
  }
}
