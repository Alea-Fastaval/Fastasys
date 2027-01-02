import { formatConventionDate, formatConventionDateTime } from '@shared/utils';
import { Input } from '../../../shared/components/input/input';
import { Component, HostListener, WritableSignal, computed, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Participant, ParticipantDetails, ParticipantOptions } from '@shared/types';
import { Badge, NotificationOutlet, Card, Button, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { ParticipantWearComponent } from '../participant-wear/participant-wear';
import { ParticipantEntranceFoodComponent } from '../participant-entrance-food/participant-entrance-food';
import { ParticipantSleepingComponent } from '../participant-sleeping/participant-sleeping';
import { ParticipantActivitiesComponent } from '../participant-activities/participant-activities';
import { ParticipantActivitySignupsComponent } from '@features/activities/public-api';
import { ParticipantIdCardComponent } from '../participant-id-card/participant-id-card';
import { ParticipantHeroTasksComponent } from '../participant-hero-tasks/participant-hero-tasks';
import { ParticipantHeroSignupsComponent } from '../participant-hero-signups/participant-hero-signups';
import { ParticipantActionsComponent } from '../participant-actions/participant-actions';
import {
  ParticipantPriceComponent,
  priceText,
  PARTICIPANT_BANK_PAYMENT_PERMISSION,
  ParticipantPaymentsComponent,
} from '@features/payments/public-api';
import { ParticipantSheetPreviewComponent } from '../participant-sheet-preview/participant-sheet-preview';
import {
  PRONOUN_CODES,
  PRONOUN_FIRST_CHOICES,
  PronounChoice,
  changeFirstPronoun,
  hasSecondPronoun,
  formatBirthDate,
  pronounText,
  pronounValue,
  pronounWord,
  sortByDanish,
  toPronounChoice,
} from '../participant-format';

export type FieldKind = 'text' | 'number' | 'optionalNumber' | 'yesNo' | 'date' | 'select' | 'pronouns' | 'textarea';

export interface SelectOption {
  value: string | number | null;
  // Shown as is; null means translate labelKey instead
  label: string | null;
  labelKey?: string;
}

// A field on the previous system participant page that can be edited by clicking it
export interface EditableField {
  // The API field name (PUT /api/participants/:id/fields/:field)
  field: string;
  // Translation key of the label
  label: string;
  kind: FieldKind;
  value: (p: Participant) => string | number | boolean | null;
  // The shown text, for the kinds that don't format themselves
  text?: (p: Participant) => string;
  options?: () => SelectOption[];
}

export interface FieldEditor {
  field: string;
  value: string | number | boolean | null;
  pronouns: PronounChoice;
}

// A field from the previous system that is only shown here
export interface ShownField {
  label: string;
  text: (p: Participant, d: ParticipantDetails) => string;
}

export interface NoteField extends EditableField {
  // Signup notes are only shown when the participant gave one (the key exists in the previous system deltager_note)
  optional: boolean;
}

const details = (p: Participant): ParticipantDetails => p.details as ParticipantDetails;

// The value sent to the API for what is in the editor
export function editorValue(kind: FieldKind, editor: FieldEditor): string | number | boolean | null {
  switch (kind) {
    case 'number':
      return editor.value === '' || editor.value === null ? 0 : Number(editor.value);
    case 'optionalNumber':
      return editor.value === '' || editor.value === null ? null : Number(editor.value);
    case 'date':
      return editor.value === '' ? null : editor.value;
    case 'pronouns':
      return pronounValue(editor.pronouns);
    default:
      return editor.value;
  }
}

// The previous system deltager/visdeltager/:id:. Only the sections that belong to ported features are shown; the sections for
// entrance/food, ID card, sleeping, wear, price breakdown, activities and hero force come with those features.
import { JuniorPlaceOfferComponent } from './junior-place-offer/junior-place-offer';

@Component({
  selector: 'app-participant-detail',
  imports: [
    NotificationOutlet,
    Badge,
    Input,
    Select,
    SelectChoice,
    Button,
    FormsModule,
    NgTemplateOutlet,
    Card,
    TranslatePipe,
    ParticipantWearComponent,
    ParticipantEntranceFoodComponent,
    ParticipantSleepingComponent,
    ParticipantPriceComponent,
    ParticipantActivitiesComponent,
    ParticipantActivitySignupsComponent,
    ParticipantIdCardComponent,
    ParticipantHeroTasksComponent,
    ParticipantHeroSignupsComponent,
    ParticipantActionsComponent,
    ParticipantSheetPreviewComponent,
    ParticipantPaymentsComponent,
    JuniorPlaceOfferComponent,
  ],
  templateUrl: './participant-detail.html',
  styleUrl: './participant-detail.scss',
})
export class ParticipantDetailComponent {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly translation = inject(TranslationService);
  private readonly auth = inject(AuthService);
  public readonly mayManageBankPayments = computed(
    () => this.auth.currentUser()?.privileges.includes(PARTICIPANT_BANK_PAYMENT_PERMISSION) === true,
  );
  // The seat editor (Aktiviteter "Ret/slet") also needs the right to edit activities. The previous system: Activity-admin,
  // Infonaut or admin.
  private readonly mayEditSeats = computed(() => this.auth.hasPrivilege('team_assignment_edit'));
  // The Indgang/Mad box's "Ret/slet" link to the edit page's Indgang and Mad parts, for users who may change either
  public readonly mayEditEntranceFood = inject(AuthService).hasPrivilege(
    'entrance_participant_edit',
    'food_participant_edit',
  );
  // The Wear box's "Ret/slet" link to the same page, for the participant's wear
  public readonly mayEditWear = inject(AuthService).hasPrivilege('wear_participant_edit');
  // The Heltestyrken, Tilmeldinger box's "Ret/slet" link
  public readonly mayEditHeroSignups = inject(AuthService).hasPrivilege('hero_force_participant_edit');

  public readonly participant = signal<Participant | null>(null);
  public readonly notFound = signal(false);
  public readonly options = signal<ParticipantOptions | null>(null);
  public readonly editor = signal<FieldEditor | null>(null);
  public readonly busy = signal(false);
  // The field that was just saved or failed, for the previous system' green/red flash
  public readonly saved = signal<string | null>(null);
  public readonly failed = signal<string | null>(null);
  public readonly errorKey = signal<string | null>(null);
  // "Nyt kodeord": the participant's new password, shown once (the API keeps only its hash)
  public readonly newPassword = signal<string | null>(null);
  public readonly passwordBusy = signal(false);
  public readonly revokeAccessBusy = signal(false);
  public readonly signupAccessRevoked = signal(false);

  public readonly pronounFirstChoices = PRONOUN_FIRST_CHOICES;
  public readonly pronounCodes = PRONOUN_CODES;
  public readonly pronounWord = pronounWord;
  public readonly hasSecondPronoun = hasSecondPronoun;
  public readonly formatBirthDate = formatBirthDate;

  private readonly categoryOptions = computed<SelectOption[]>(() =>
    (this.options()?.categories ?? []).map(c => ({ value: c.id, label: c.name })),
  );
  private readonly countryOptions = computed<SelectOption[]>(() =>
    sortByDanish(this.options()?.countries ?? [], c => c.nameDanish).map(c => ({ value: c.code, label: c.nameDanish })),
  );
  private readonly areaOptions = computed<SelectOption[]>(() => [
    { value: null, label: null, labelKey: 'participants.noOrganizerArea' },
    ...sortByDanish(this.options()?.organizerAreas ?? [], a => a.nameDanish).map(a => ({
      value: a.id,
      label: a.nameDanish,
    })),
  ]);
  private readonly languageOptions: SelectOption[] = [
    { value: 'Danish', label: null, labelKey: 'participants.preferredLanguages.Danish' },
    { value: 'English', label: null, labelKey: 'participants.preferredLanguages.English' },
  ];

  // The previous system "Personlig info", the part every user with access sees. Navn and Adresse are one field each in
  // The previous system; they are split so a name or address with spaces is not split wrongly (agreed 2026-11-11).
  public readonly personalFields: EditableField[] = [
    { field: 'birthDate', label: 'participants.fields.birthDate', kind: 'date', value: p => p.birthDate ?? '' },
    {
      field: 'categoryId',
      label: 'participants.fields.category',
      kind: 'select',
      value: p => p.categoryId,
      text: p => p.categoryName,
      options: () => this.categoryOptions(),
    },
    { field: 'amountPaid', label: 'participants.fields.amountPaid', kind: 'number', value: p => p.amountPaid },
    { field: 'firstName', label: 'participants.fields.firstName', kind: 'text', value: p => p.firstName },
    { field: 'lastName', label: 'participants.fields.lastName', kind: 'text', value: p => p.lastName },
    { field: 'addressLine1', label: 'participants.fields.addressLine1', kind: 'text', value: p => p.addressLine1 },
    { field: 'addressLine2', label: 'participants.fields.addressLine2', kind: 'text', value: p => p.addressLine2 },
    { field: 'zipCode', label: 'participants.fields.zipCode', kind: 'text', value: p => p.zipCode },
    { field: 'city', label: 'participants.fields.city', kind: 'text', value: p => p.city },
    { field: 'phoneNumber', label: 'participants.fields.phoneNumber', kind: 'text', value: p => p.phoneNumber },
    {
      field: 'countryCode',
      label: 'participants.fields.country',
      kind: 'select',
      value: p => p.countryCode,
      text: p => p.countryName,
      options: () => this.countryOptions(),
    },
    { field: 'email', label: 'participants.fields.email', kind: 'text', value: p => p.email },
    { field: 'nickname', label: 'participants.fields.nickname', kind: 'text', value: p => p.nickname },
    {
      field: 'pronouns',
      label: 'participants.fields.pronouns',
      kind: 'pronouns',
      value: p => p.pronouns,
      text: p => pronounText(p.pronouns, p.preferredLanguage),
    },
    // The previous system shows the stored code (da, en); its select says dansk and engelsk
    {
      field: 'preferredLanguage',
      label: 'participants.fields.preferredLanguage',
      kind: 'select',
      value: p => p.preferredLanguage,
      text: p => (p.preferredLanguage === 'Danish' ? 'da' : 'en'),
      options: () => this.languageOptions,
    },
  ];

  private readonly registrationFieldNames = new Set([
    'birthDate',
    'categoryId',
    'amountPaid',
    'firstName',
    'lastName',
    'nickname',
    'pronouns',
  ]);
  public readonly registrationFields = this.personalFields.filter(def => this.registrationFieldNames.has(def.field));
  public readonly contactFields = this.personalFields.filter(def => !this.registrationFieldNames.has(def.field));

  public readonly organizerFields: EditableField[] = [
    {
      field: 'organizerAreaId',
      label: 'participants.fields.organizerArea',
      kind: 'select',
      value: p => details(p).organizerAreaId,
      text: p => details(p).organizerAreaName ?? '',
      options: () => this.areaOptions(),
    },
    {
      field: 'isAuthorOrDesigner',
      label: 'participants.fields.isAuthorOrDesigner',
      kind: 'yesNo',
      value: p => details(p).isAuthorOrDesigner,
    },
    {
      field: 'extraVouchers',
      label: 'participants.fields.extraVouchers',
      kind: 'number',
      value: p => details(p).extraVouchers,
    },
  ];

  // The previous system shows the raw set values
  public readonly languageFields: ShownField[] = [
    {
      label: 'participants.fields.activityLanguages',
      text: (_, d) => d.activityLanguages.map(l => LANGUAGE_VALUES[l]).join(', '),
    },
  ];

  public readonly preferenceFields: EditableField[] = [
    {
      field: 'desiredHeroTasks',
      label: 'participants.fields.desiredHeroTasks',
      kind: 'number',
      value: p => details(p).desiredHeroTasks,
    },
    {
      field: 'desiredActivities',
      label: 'participants.fields.desiredActivities',
      kind: 'number',
      value: p => details(p).desiredActivities,
    },
    {
      field: 'superGameMaster',
      label: 'participants.fields.superGameMaster',
      kind: 'yesNo',
      value: p => details(p).superGameMaster,
    },
    {
      field: 'maxGameMasterRuns',
      label: 'participants.fields.maxGameMasterRuns',
      kind: 'optionalNumber',
      value: p => details(p).maxGameMasterRuns,
    },
    {
      field: 'juniorGameMaster',
      label: 'participants.fields.juniorGameMaster',
      kind: 'yesNo',
      value: p => details(p).juniorGameMaster,
    },
    {
      field: 'superRulesGuide',
      label: 'participants.fields.superRulesGuide',
      kind: 'yesNo',
      value: p => details(p).superRulesGuide,
    },
    {
      field: 'maxRulesGuideGames',
      label: 'participants.fields.maxRulesGuideGames',
      kind: 'optionalNumber',
      value: p => details(p).maxRulesGuideGames,
    },
    {
      field: 'setupHelpMonday',
      label: 'participants.fields.setupHelpMonday',
      kind: 'yesNo',
      value: p => details(p).setupHelpMonday,
    },
    {
      field: 'setupHelpTuesday',
      label: 'participants.fields.setupHelpTuesday',
      kind: 'yesNo',
      value: p => details(p).setupHelpTuesday,
    },
    {
      field: 'financialSupport',
      label: 'participants.fields.financialSupport',
      kind: 'yesNo',
      value: p => details(p).financialSupport,
    },
  ];

  public readonly statusFields: EditableField[] = [
    { field: 'isAnnulled', label: 'participants.fields.isAnnulled', kind: 'yesNo', value: p => details(p).isAnnulled },
    {
      field: 'isActivityLocked',
      label: 'participants.fields.isActivityLocked',
      kind: 'yesNo',
      value: p => details(p).isActivityLocked,
    },
  ];

  public readonly otherFields: EditableField[] = [
    { field: 'youthClub', label: 'participants.fields.youthClub', kind: 'text', value: p => details(p).youthClub },
    {
      field: 'photoConsent',
      label: 'participants.fields.photoConsent',
      kind: 'yesNo',
      value: p => details(p).photoConsent,
    },
  ];

  // The previous system "Admin-noter (internt)", "Beskeder til deltageren (fra Fastaval)", "Økonomi-note" and the notes from
  // the signup, in the order of Deltagere::$note_names
  public readonly noteFields: NoteField[] = [
    {
      field: 'adminNote',
      label: 'participants.notes.adminNote',
      kind: 'textarea',
      optional: false,
      value: p => details(p).adminNote,
    },
    {
      field: 'messageToParticipant',
      label: 'participants.notes.messageToParticipant',
      kind: 'textarea',
      optional: false,
      value: p => details(p).messageToParticipant,
    },
    {
      field: 'paymentNote',
      label: 'participants.notes.paymentNote',
      kind: 'textarea',
      optional: false,
      value: p => details(p).paymentNote,
    },
    {
      field: 'commentNote',
      label: 'participants.notes.commentNote',
      kind: 'textarea',
      optional: true,
      value: p => details(p).commentNote,
    },
    {
      field: 'heroForceNote',
      label: 'participants.notes.heroForceNote',
      kind: 'textarea',
      optional: true,
      value: p => details(p).heroForceNote,
    },
    {
      field: 'juniorContact',
      label: 'participants.notes.juniorContact',
      kind: 'textarea',
      optional: true,
      value: p => details(p).juniorContact,
    },
    {
      field: 'juniorComment',
      label: 'participants.notes.juniorComment',
      kind: 'textarea',
      optional: true,
      value: p => details(p).juniorComment,
    },
    {
      field: 'sleepingNote',
      label: 'participants.notes.sleepingNote',
      kind: 'textarea',
      optional: true,
      value: p => details(p).sleepingNote,
    },
  ];

  public readonly formatConventionDate = formatConventionDate;
  public readonly formatConventionDateTime = formatConventionDateTime;

  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe(params => {
      this.load(params.get('id') ?? '');
    });
  }

  public initials(p: Participant): string {
    return [p.firstName, p.lastName]
      .map(name => Array.from(name.trim())[0] ?? '')
      .join('')
      .toLocaleUpperCase();
  }

  public visibleNotes(p: Participant): NoteField[] {
    return this.noteFields.filter(note => !note.optional || note.value(p) !== null);
  }

  // The previous system shows the Aktiviteter "Ret/slet" link unless the participant is activity-locked (Aktivitets-låst: ja) or the
  // user is read-only. Only participant editors get the details, which say whether the participant is locked.
  public canEditSeats(p: Participant): boolean {
    return this.mayEditSeats() && this.canEditSignups(p);
  }

  // The Aktivitetstilmeldinger box's rows and "Ret/slet" link: for participant editors, unless the participant is
  // activity-locked
  public canEditSignups(p: Participant): boolean {
    return p.details !== null && !p.details.isActivityLocked;
  }

  // "Afregnet ved check-in": what the participant paid (or got back) at check-in, e.g. "150 DKK"
  public checkInBalanceText(balance: number): string {
    return priceText(balance, this.translation.currentLang());
  }

  // The Pris box's "Forudbetalt": what was paid before check-in, so the differences stay what they were at check-in
  // (agreed 2026-12-08). The previous system showed betalt_beloeb, which check-in sets to the check-in total.
  public prepaid(p: Participant): number {
    return p.amountPaid - (p.checkInBalance ?? 0);
  }

  public selectedLabel(def: EditableField, p: Participant): string {
    if (def.text) return def.text(p);
    const option = def.options?.().find(o => o.value === def.value(p));
    return option?.label ?? '';
  }

  public startEdit(def: EditableField, p: Participant): void {
    if (!p.canEdit || this.busy()) return;
    const value = def.value(p);
    this.editor.set({
      field: def.field,
      value: value ?? (def.kind === 'textarea' ? '' : value),
      pronouns: toPronounChoice(p.pronouns),
    });
  }

  public cancelEdit(): void {
    this.editor.set(null);
  }

  public changeFirstPronoun(first: string): void {
    const editor = this.editor();
    if (editor) this.editor.set({ ...editor, pronouns: changeFirstPronoun(editor.pronouns, first) });
  }

  public changeSecondPronoun(second: string): void {
    const editor = this.editor();
    if (editor) this.editor.set({ ...editor, pronouns: { ...editor.pronouns, second } });
  }

  // The pronouns can't be saved until some are picked: "not given" can't be chosen (2026-11-21)
  public canSubmit(def: EditableField, editor: FieldEditor): boolean {
    return !this.busy() && (def.kind !== 'pronouns' || editor.pronouns.first !== '');
  }

  public submitEdit(def: EditableField): void {
    const editor = this.editor();
    const participant = this.participant();
    if (!editor || !participant || !this.canSubmit(def, editor)) return;

    this.busy.set(true);
    this.http
      .put<Participant>(`/api/participants/${participant.id}/fields/${def.field}`, {
        value: editorValue(def.kind, editor),
      })
      .subscribe({
        next: updated => {
          this.participant.set(updated);
          this.editor.set(null);
          this.busy.set(false);
          this.errorKey.set(null);
          this.blink(this.saved, def.field);
        },
        error: () => {
          this.busy.set(false);
          this.errorKey.set('fieldUpdateFailed');
          this.blink(this.failed, def.field);
        },
      });
  }

  // "Nyt kodeord" (agreed 2026-12-07): a new 6-digit password for the participant's signup and the Fastaval app. The old
  // one stops working, so the user confirms first.
  public createPassword(p: Participant): void {
    if (this.passwordBusy() || !confirm(this.translation.translate('participants.newPassword.confirm'))) return;

    this.passwordBusy.set(true);
    this.newPassword.set(null);
    this.http.post<{ password: string }>(`/api/participants/${p.id}/password`, null).subscribe({
      next: response => {
        this.passwordBusy.set(false);
        this.errorKey.set(null);
        this.newPassword.set(response.password);
      },
      error: () => {
        this.passwordBusy.set(false);
        this.errorKey.set('passwordCreateFailed');
      },
    });
  }

  public revokeSignupAccess(p: Participant): void {
    if (
      !p.canRevokeSignupAccess ||
      this.revokeAccessBusy() ||
      !confirm(this.translation.translate('participants.signupAccess.confirm'))
    )
      return;
    this.revokeAccessBusy.set(true);
    this.signupAccessRevoked.set(false);
    this.http.post<unknown>(`/api/admin/participants/${p.id}/signup-access/revoke`, null).subscribe({
      next: () => {
        this.revokeAccessBusy.set(false);
        if (this.participant()?.id === p.id) {
          this.errorKey.set(null);
          this.signupAccessRevoked.set(true);
        }
      },
      error: () => {
        this.revokeAccessBusy.set(false);
        if (this.participant()?.id === p.id) this.errorKey.set('signupAccessRevokeFailed');
      },
    });
  }

  // The previous system: the left and right arrow keys show the previous and next participant, unless the user is typing
  @HostListener('document:keyup', ['$event'])
  public onKeyUp(event: KeyboardEvent): void {
    if ((event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') || event.altKey || event.ctrlKey) return;
    const target = event.target as HTMLElement | null;
    if (target?.closest('textarea, input, select, app-select') || this.editor()) return;

    const participant = this.participant();
    const id = event.key === 'ArrowLeft' ? participant?.previousId : participant?.nextId;
    if (id) this.router.navigate(['/participants', id]);
  }

  // After a signup wish was changed or deleted in the Aktivitetstilmeldinger box (the previous system reloads the page)
  public refresh(): void {
    const id = this.participant()?.id;
    if (id === undefined) return;
    this.http.get<Participant>(`/api/participants/${id}`).subscribe({
      next: participant => this.participant.set(participant),
      error: () => this.notFound.set(true),
    });
  }

  private load(id: string): void {
    this.participant.set(null);
    this.notFound.set(false);
    this.editor.set(null);
    this.newPassword.set(null);
    this.signupAccessRevoked.set(false);
    this.http.get<Participant>(`/api/participants/${id}`).subscribe({
      next: participant => {
        this.participant.set(participant);
        if (participant.canEdit && !this.options()) this.loadOptions();
      },
      error: () => this.notFound.set(true),
    });
  }

  private loadOptions(): void {
    this.http.get<ParticipantOptions>('/api/participants/options').subscribe({
      next: options => this.options.set(options),
      error: err => console.error('Failed to load participant options:', err),
    });
  }

  private blink(target: WritableSignal<string | null>, field: string): void {
    target.set(field);
    setTimeout(() => {
      if (target() === field) target.set(null);
    }, 2000);
  }
}

// The previous system deltagere.sprog values
const LANGUAGE_VALUES: Record<string, string> = { Danish: 'dansk', English: 'engelsk', Scandinavian: 'skandinavisk' };
