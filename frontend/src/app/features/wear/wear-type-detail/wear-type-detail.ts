import { WearApi } from '../wear-api';
import { Component, DestroyRef, OnInit, inject, signal, input } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { WearAttribute, WearTypeDetail } from '@shared/types';
import { Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { priceText } from '@features/payments/public-api';
import { KindGroup, byKind, kindKey } from '../wear-texts';

// The previous system wear/viswear/:id: (showwear.phtml): "Wear: {navn} - ret/slet", Id, Navn, Engelsk titel, Beskrivelse,
// Engelsk beskrivelse, Maks bestilling and Påkrævet; each variant with its attributes by kind; and the prices (Id,
// Brugerkategori, Pris)
@Component({
  selector: 'app-wear-type-detail',
  imports: [Button, Card, TranslatePipe],
  templateUrl: './wear-type-detail.html',
  styleUrl: './wear-type-detail.scss',
})
export class WearTypeDetailComponent implements OnInit {
  private readonly wearApi = inject(WearApi);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);

  public readonly inlineId = input<number>();

  public readonly mayEdit = inject(AuthService).hasPrivilege('wear_edit');
  public readonly wear = signal<WearTypeDetail | null>(null);
  public readonly notFound = signal(false);
  private readonly translation = inject(TranslationService);
  public priceText(amount: number): string {
    return priceText(amount, this.translation.currentLang());
  }
  public readonly kindKey = kindKey;

  public ngOnInit(): void {
    const id = this.inlineId() ?? this.route.snapshot.paramMap.get('id');
    this.wearApi
      .type(id)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: wear => this.wear.set(wear),
        error: () => this.notFound.set(true),
      });
  }

  public groups(variant: WearAttribute[]): KindGroup[] {
    return byKind(variant);
  }
}
