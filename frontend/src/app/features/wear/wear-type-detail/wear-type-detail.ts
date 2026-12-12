import { Component, DestroyRef, Input, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpClient } from '@angular/common/http';
import { ActivatedRoute } from '@angular/router';
import { WearAttribute, WearTypeDetail } from '@shared/types';
import { Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';
import { priceText } from '../../participants/participant-price/participant-price';
import { WearFlashService } from '../wear-flash.service';
import { KindGroup, byKind, kindKey } from '../wear-texts';

// Infosys wear/viswear/:id: (showwear.phtml): "Wear: {navn} - ret/slet", Id, Navn, Engelsk titel, Beskrivelse,
// Engelsk beskrivelse, Maks bestilling and Påkrævet; each variant with its attributes by kind; and the prices (Id,
// Brugerkategori, Pris)
@Component({
  selector: 'app-wear-type-detail',
  imports: [Button, Card, TranslatePipe],
  templateUrl: './wear-type-detail.html',
  styleUrl: './wear-type-detail.scss',
})
export class WearTypeDetailComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);

  @Input() public inlineId?: number;

  public readonly flash = inject(WearFlashService).take();
  public readonly mayEdit = inject(AuthService).hasPrivilege('wear_edit');
  public readonly wear = signal<WearTypeDetail | null>(null);
  public readonly notFound = signal(false);
  public readonly priceText = priceText;
  public readonly kindKey = kindKey;

  public ngOnInit(): void {
    const id = this.inlineId ?? this.route.snapshot.paramMap.get('id');
    this.http
      .get<WearTypeDetail>(`/api/wear-types/${id}`)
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
