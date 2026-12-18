import {
  NotificationOutlet,
  Notifications,
  Card,
  Button,
  Input,
  Checkbox,
  Select,
  SelectChoice,
} from '@shared/components';
import { Component, OnInit, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  Country,
  GameOption,
  OrganizerArea,
  PARTICIPANT_LANGUAGES,
  PREFERRED_LANGUAGES,
  Participant,
  ParticipantCategory,
  ParticipantFieldsDto,
  ParticipantLanguage,
  ParticipantOptions,
  PreferredLanguage,
  UpdateParticipantDto,
} from '@shared/types';
import { TranslatePipe } from '@shared/pipes';
import { sortByDanish } from '../participant-format';

// Number inputs can be left empty, so they are nullable until the form is submitted
export interface ParticipantForm {
  birthDate: string;
  categoryId: number;
  amountPaid: number | null;
  hasAuditedPayments?: boolean;
  firstName: string;
  lastName: string;
  email: string;
  addressLine1: string;
  addressLine2: string;
  zipCode: string;
  city: string;
  phoneNumber: string;
  preferredLanguage: PreferredLanguage;
  activityLanguages: ParticipantLanguage[];
  superHero: boolean;
  isAuthorOrDesigner: boolean;
  setupHelpMonday: boolean;
  setupHelpTuesday: boolean;
  desiredActivities: number | null;
  desiredHeroTasks: number | null;
  isAnnulled: boolean;
  superGameMaster: boolean;
  youthClub: string;
  countryCode: string;
  organizerAreaId: number | null;
  gameActivityId: number | null;
}

// The previous system create form has no preselected values, so the browser shows the first option of each select:
// nej, da and the category with the lowest id; no language is ticked (the participant then gets dansk). Empty
// number fields become 0 (PHP intval). Land starts as Danmark, the column's default.
export function newParticipantForm(categories: ParticipantCategory[]): ParticipantForm {
  return {
    birthDate: '',
    categoryId: categories[0]?.id ?? 1,
    amountPaid: null,
    firstName: '',
    lastName: '',
    email: '',
    addressLine1: '',
    addressLine2: '',
    zipCode: '',
    city: '',
    phoneNumber: '',
    preferredLanguage: 'Danish',
    activityLanguages: [],
    superHero: false,
    isAuthorOrDesigner: false,
    setupHelpMonday: false,
    setupHelpTuesday: false,
    desiredActivities: null,
    desiredHeroTasks: null,
    isAnnulled: false,
    superGameMaster: false,
    youthClub: '',
    countryCode: 'DK',
    organizerAreaId: null,
    gameActivityId: null,
  };
}

export function toForm(p: Participant): ParticipantForm {
  const d = p.details;
  return {
    birthDate: p.birthDate ?? '',
    categoryId: p.categoryId,
    amountPaid: p.amountPaid,
    hasAuditedPayments: p.hasAuditedPayments,
    firstName: p.firstName,
    lastName: p.lastName,
    email: p.email,
    addressLine1: p.addressLine1,
    addressLine2: p.addressLine2,
    zipCode: p.zipCode,
    city: p.city,
    phoneNumber: p.phoneNumber,
    preferredLanguage: p.preferredLanguage,
    activityLanguages: d?.activityLanguages ?? [],
    superHero: d?.superHero ?? false,
    isAuthorOrDesigner: d?.isAuthorOrDesigner ?? false,
    setupHelpMonday: d?.setupHelpMonday ?? false,
    setupHelpTuesday: d?.setupHelpTuesday ?? false,
    desiredActivities: d?.desiredActivities ?? 0,
    desiredHeroTasks: d?.desiredHeroTasks ?? 0,
    isAnnulled: d?.isAnnulled ?? false,
    superGameMaster: d?.superGameMaster ?? false,
    youthClub: d?.youthClub ?? '',
    countryCode: p.countryCode,
    organizerAreaId: d?.organizerAreaId ?? null,
    gameActivityId: d?.gameActivityId ?? null,
  };
}

export function toFieldsDto(form: ParticipantForm): ParticipantFieldsDto {
  return {
    birthDate: form.birthDate === '' ? null : form.birthDate,
    categoryId: form.categoryId,
    amountPaid: form.amountPaid ?? 0,
    firstName: form.firstName,
    lastName: form.lastName,
    email: form.email,
    addressLine1: form.addressLine1,
    addressLine2: form.addressLine2,
    zipCode: form.zipCode,
    city: form.city,
    phoneNumber: form.phoneNumber,
    preferredLanguage: form.preferredLanguage,
    superHero: form.superHero,
    isAuthorOrDesigner: form.isAuthorOrDesigner,
    setupHelpMonday: form.setupHelpMonday,
    setupHelpTuesday: form.setupHelpTuesday,
    desiredActivities: form.desiredActivities ?? 0,
    desiredHeroTasks: form.desiredHeroTasks ?? 0,
    superGameMaster: form.superGameMaster,
    youthClub: form.youthClub,
    countryCode: form.countryCode,
    organizerAreaId: form.organizerAreaId,
    gameActivityId: form.gameActivityId,
    activityLanguages: form.activityLanguages,
  };
}

export function toUpdateDto(form: ParticipantForm): UpdateParticipantDto {
  return { ...toFieldsDto(form), isAnnulled: form.isAnnulled };
}

// The previous system deltager/opret (create) and deltager/retdeltager/:id: (edit). The previous system ignores Land, Arrangørområde,
// Scenarie and (on create) the activity languages in these forms; they are saved here (fixed 2026-11-11).
@Component({
  selector: 'app-participant-form',
  imports: [
    NotificationOutlet,
    Select,
    SelectChoice,
    Button,
    Input,
    Checkbox,
    FormsModule,
    NgTemplateOutlet,
    Card,
    TranslatePipe,
  ],
  templateUrl: './participant-form.html',
  styleUrl: './participant-form.scss',
})
export class ParticipantFormComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly notifications = inject(Notifications);

  public readonly preferredLanguages = PREFERRED_LANGUAGES;
  public readonly participantLanguages = PARTICIPANT_LANGUAGES;
  // The previous system number inputs for the desired activities and hero tasks
  public readonly desiredMin = 0;
  public readonly desiredMax = 10;

  public readonly participantId = signal<number | null>(null);
  public readonly participantName = signal('');
  // Whether the participant is annulled as stored, which decides between "Slet deltager" and "Annuller tilmelding"
  public readonly storedAnnulled = signal(false);
  public readonly categories = signal<ParticipantCategory[]>([]);
  // Sorted by Danish name, as the previous system does
  public readonly countries = signal<Country[]>([]);
  public readonly organizerAreas = signal<OrganizerArea[]>([]);
  public readonly games = signal<GameOption[]>([]);
  public readonly form = signal<ParticipantForm | null>(null);
  public readonly notFound = signal(false);
  public readonly busy = signal(false);
  public readonly errorKey = signal<string | null>(null);
  public readonly confirmingDelete = signal(false);
  public readonly createAttempted = signal(false);

  public ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    this.http.get<ParticipantOptions>('/api/participants/options').subscribe({
      next: options => {
        this.categories.set(options.categories);
        this.countries.set(sortByDanish(options.countries, c => c.nameDanish));
        this.organizerAreas.set(sortByDanish(options.organizerAreas, a => a.nameDanish));
        this.games.set(sortByDanish(options.games, g => g.title));
        if (!id) this.form.set(newParticipantForm(options.categories));
      },
      error: err => console.error('Failed to load participant options:', err),
    });
    if (!id) return;

    this.participantId.set(Number(id));
    this.http.get<Participant>(`/api/participants/${id}`).subscribe({
      next: participant => {
        // The previous system Deltagere::getName: the nickname, or else the legal name
        this.participantName.set(participant.nickname || `${participant.firstName} ${participant.lastName}`.trim());
        this.storedAnnulled.set(participant.details?.isAnnulled ?? false);
        this.form.set(toForm(participant));
      },
      error: () => this.notFound.set(true),
    });
  }

  public hasLanguage(form: ParticipantForm, language: ParticipantLanguage): boolean {
    return form.activityLanguages.includes(language);
  }

  public toggleLanguage(form: ParticipantForm, language: ParticipantLanguage, checked: boolean): void {
    const others = form.activityLanguages.filter(l => l !== language);
    form.activityLanguages = checked ? [...others, language] : others;
  }

  public createCategoryInvalid(form: ParticipantForm): boolean {
    return this.participantId() === null && this.createAttempted() && !this.hasValidCategory(form);
  }

  public createLanguageInvalid(form: ParticipantForm): boolean {
    return (
      this.participantId() === null &&
      this.createAttempted() &&
      !this.preferredLanguages.includes(form.preferredLanguage)
    );
  }

  private hasValidCategory(form: ParticipantForm): boolean {
    return this.categories().some(category => category.id === form.categoryId);
  }

  public submit(): void {
    const form = this.form();
    if (!form) return;

    const id = this.participantId();
    if (id === null) {
      this.createAttempted.set(true);
      if (this.createCategoryInvalid(form) || this.createLanguageInvalid(form)) return;
    }

    this.busy.set(true);
    this.errorKey.set(null);

    if (id === null) {
      this.http.post<Participant>('/api/participants', toFieldsDto(form)).subscribe({
        next: created => {
          this.notifications.showTranslated('success', 'participants.messages.created');
          this.router.navigate(['/participants', created.id]);
        },
        error: () => {
          // The previous system goes to the participants overview with the error
          this.notifications.showTranslated('error', 'participants.messages.createFailed');
          this.router.navigate(['/participants']);
        },
      });
      return;
    }

    this.http.put<Participant>(`/api/participants/${id}`, toUpdateDto(form)).subscribe({
      next: () => {
        this.notifications.showTranslated('success', 'participants.messages.updated');
        this.router.navigate(['/participants', id]);
      },
      error: () => {
        // The previous system shows the edit form again with the error
        this.busy.set(false);
        this.errorKey.set('updateFailed');
      },
    });
  }

  // The previous system "Fortryd" on the create form posts the form without "Opret deltager", which reports
  // "Kunne ikke oprette deltageren." on the overview (kept, as for activities)
  public cancel(): void {
    this.notifications.showTranslated('error', 'participants.messages.createFailed');
    this.router.navigate(['/participants']);
  }

  // The previous system "Annuller tilmelding": only sets annulled
  public annul(): void {
    const id = this.participantId();
    if (id === null) return;

    this.busy.set(true);
    this.http.put<Participant>(`/api/participants/${id}/fields/isAnnulled`, { value: true }).subscribe({
      next: () => {
        this.notifications.showTranslated('success', 'participants.messages.annulled');
        this.router.navigate(['/participants', id]);
      },
      error: () => {
        this.busy.set(false);
        this.errorKey.set('updateFailed');
      },
    });
  }

  // The previous system "Slet deltager" shows a confirmation first
  public askDelete(): void {
    this.confirmingDelete.set(true);
  }

  // The previous system "Slet for pokker": goes to the participants overview, or back to the participant with an error
  public confirmDelete(): void {
    const id = this.participantId();
    if (id === null) return;

    this.busy.set(true);
    this.http.delete(`/api/participants/${id}`).subscribe({
      next: () => {
        this.router.navigate(['/participants']);
      },
      error: () => {
        this.notifications.showTranslated('error', 'participants.messages.deleteFailed');
        this.router.navigate(['/participants', id]);
      },
    });
  }

  // The previous system "Nej, live and let live" posts the confirmation without deleting; it goes back to the participant
  public cancelDelete(): void {
    this.router.navigate(['/participants', this.participantId()]);
  }
}
