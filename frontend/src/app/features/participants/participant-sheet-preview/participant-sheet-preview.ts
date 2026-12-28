import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnChanges, inject, signal, input } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import { Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { formatConventionDateTime } from '@shared/utils';

interface SheetActivity {
  title: string;
  titleEnglish: string;
  role: 'GameMaster' | 'Player';
  runNumber: number;
  startsAt: string;
  endsAt: string;
  meetingRoom: string | null;
  runRoom: string;
}

interface SheetTicket {
  name: string;
  group: 'entrance' | 'sleeping' | 'other';
  day: string;
  isAllConvention: boolean;
}

interface LocalizedName {
  name: string;
  nameEnglish: string;
}

interface ParticipantSheet {
  displayName: string;
  messageToParticipant: string;
  isBasedOnStaffCheckIn: boolean;
  activities: SheetActivity[];
  heroShifts: { title: string; startsAt: string; endsAt: string; arrival?: string | null; meetingPlace?: string }[];
  tickets: SheetTicket[];
  lodging?: { date: string; room: string }[];
  meals: (LocalizedName & {
    day: string;
    quantity: number;
    servingWindows: { startsAt: string; endsAt: string }[];
  })[];
  wear: (LocalizedName & { quantity: number; variants: LocalizedName[] })[];
}

@Component({
  selector: 'app-participant-sheet-preview',
  imports: [Button, Card, TranslatePipe],
  templateUrl: './participant-sheet-preview.html',
  styleUrl: './participant-sheet-preview.scss',
})
export class ParticipantSheetPreviewComponent implements OnChanges {
  private readonly http = inject(HttpClient);
  private readonly translation = inject(TranslationService);
  private readonly untilDestroyed = takeUntilDestroyed<ParticipantSheet>();
  private request?: Subscription;

  public readonly participantId = input.required<number>();
  public readonly isOpen = signal(false);
  public readonly sheet = signal<ParticipantSheet | null>(null);
  public readonly error = signal<'unavailable' | 'failed' | null>(null);
  public readonly ticketGroups = ['entrance', 'sleeping', 'other'] as const;
  public readonly formatDateTime = formatConventionDateTime;

  public ngOnChanges(): void {
    this.closePreview();
  }

  public togglePreview(): void {
    if (this.isOpen()) {
      this.closePreview();
      return;
    }

    this.isOpen.set(true);
    this.load();
  }

  public load(): void {
    if (!this.isOpen()) return;
    this.request?.unsubscribe();
    this.sheet.set(null);
    this.error.set(null);
    this.request = this.http
      .get<ParticipantSheet>(`/api/participants/${this.participantId()}/sheet`)
      .pipe(this.untilDestroyed)
      .subscribe({
        next: sheet => this.sheet.set(sheet),
        error: (error: HttpErrorResponse) => this.error.set(error.status === 404 ? 'unavailable' : 'failed'),
      });
  }

  public localizedName(danish: string, english: string): string {
    return this.translation.currentLang() === 'en' ? english || danish : danish || english;
  }

  public ticketsByGroup(sheet: ParticipantSheet, group: SheetTicket['group']): SheetTicket[] {
    return sheet.tickets.filter(ticket => ticket.group === group);
  }

  public variantsText(variants: LocalizedName[]): string {
    return variants.map(variant => this.localizedName(variant.name, variant.nameEnglish)).join(', ');
  }

  private closePreview(): void {
    this.request?.unsubscribe();
    this.isOpen.set(false);
    this.sheet.set(null);
    this.error.set(null);
  }
}
