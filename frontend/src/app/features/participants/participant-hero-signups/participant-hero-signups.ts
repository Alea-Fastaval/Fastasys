import { Component, inject, input } from '@angular/core';
import { ParticipantHeroSignup } from '@shared/types';
import { Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { Weekday, toConventionTime } from '@shared/utils';

// The day of a date (yyyy-MM-dd, a day in Denmark). Noon UTC is the same day in Copenhagen all year.
export function weekdayOf(date: string): Weekday {
  return toConventionTime(`${date}T12:00:00Z`).weekday;
}

// The period the previous system shows for a signup: the day's name and the hours, e.g. "Onsdag 7-12"
// (DeltagereGDSTilmeldinger::getMeaningfulPeriod: date('l ' . hours) with danishDayNames)
export function heroSignupPeriodText(
  signup: Pick<ParticipantHeroSignup, 'date' | 'hours'>,
  dayName: (weekday: Weekday) => string,
): string {
  return `${dayName(weekdayOf(signup.date))} ${signup.hours}`;
}

// The Heltestyrken, Tilmeldinger box of the previous system participant page (visdeltager.phtml, .gdsbox next to
// Aktivitetstilmeldinger): when the participant said they can help the hero force, the category in bold and the period
// ("Onsdag 7-12"), by day and time. A period for any category (the signup's) shows "Alle"; the previous system showed no name.
// The previous system's "Ret/slet" link (deltager/updategdstilmeldinger) goes to /participants/:id/hero-availability, for users
// who may change a participant's hero force (the previous system hides it from its Read-only roles).
@Component({
  selector: 'app-participant-hero-signups',
  imports: [Button, Card, TranslatePipe],
  templateUrl: './participant-hero-signups.html',
  styleUrl: './participant-hero-signups.scss',
})
export class ParticipantHeroSignupsComponent {
  private readonly translationService = inject(TranslationService);

  public readonly signups = input.required<ParticipantHeroSignup[]>();
  public readonly participantId = input.required<number>();
  public readonly canEdit = input(false);

  public periodText(signup: ParticipantHeroSignup): string {
    // Reading the signal makes the template update when the language changes, like the translate pipe
    this.translationService.translations();
    return heroSignupPeriodText(signup, weekday => this.translationService.translate(`common.weekdays.${weekday}`));
  }
}
