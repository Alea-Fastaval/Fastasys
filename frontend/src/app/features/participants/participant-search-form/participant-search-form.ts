import { Component, computed, inject, output, signal, input } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  BIRTH_DATE_RANGES,
  BirthDateRange,
  CriteriaSearchStep,
  OrganizerArea,
  PARTICIPANT_LANGUAGES,
  ParticipantCategory,
  ParticipantCriteria,
  ParticipantLanguage,
  ParticipantLodgingSearchOptions,
  SEARCH_COMBINATIONS,
  SEARCH_LOGICS,
  SearchCombination,
  SearchLogic,
  TicketTypeOption,
} from '@shared/types';
import {
  RadioChoice,
  RadioGroup,
  Input as SharedInput,
  Card,
  Checkbox,
  Button,
  Select,
  SelectChoice,
} from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { ticketSearchText, translatedShortDay } from '../../tickets/ticket-texts';

// The previous system ja/nej selects start empty, which means the field is not used
export type YesNoChoice = '' | 'ja' | 'nej';

export interface SearchForm {
  id: string;
  birthDateRange: BirthDateRange;
  birthDate: string;
  categoryId: number | null;
  firstName: string;
  lastName: string;
  nickname: string;
  email: string;
  amountPaid: string;
  address: string;
  zipCode: string;
  city: string;
  country: string;
  phoneNumber: string;
  activityLanguages: ParticipantLanguage[];
  superHero: YesNoChoice;
  desiredHeroTasks: number | null;
  setupHelpMonday: YesNoChoice;
  setupHelpTuesday: YesNoChoice;
  isAuthorOrDesigner: YesNoChoice;
  desiredActivities: number | null;
  superGameMaster: YesNoChoice;
  financialSupport: YesNoChoice;
  isAnnulled: YesNoChoice;
  youthClub: string;
  organizerAreaId: number | null;
  lodgingRoomId: number | null;
  lodgingNight: string | null;
  game: string;
  checkedInAt: string;
  isCheckedIn: YesNoChoice;
  notes: string;
  // The Indgang section, by ticket type id; a type that isn't here is not used
  tickets: Record<number, YesNoChoice>;
  logic: SearchLogic;
  combination: SearchCombination;
}

// The previous system's search box: every field empty, Fødselsdato "Før", Søgelogik "And" and "Ny søgning"
export function newSearchForm(): SearchForm {
  return {
    id: '',
    birthDateRange: 'Before',
    birthDate: '',
    categoryId: null,
    firstName: '',
    lastName: '',
    nickname: '',
    email: '',
    amountPaid: '',
    address: '',
    zipCode: '',
    city: '',
    country: '',
    phoneNumber: '',
    activityLanguages: [],
    superHero: '',
    desiredHeroTasks: null,
    setupHelpMonday: '',
    setupHelpTuesday: '',
    isAuthorOrDesigner: '',
    desiredActivities: null,
    superGameMaster: '',
    financialSupport: '',
    isAnnulled: '',
    youthClub: '',
    organizerAreaId: null,
    lodgingRoomId: null,
    lodgingNight: null,
    game: '',
    checkedInAt: '',
    isCheckedIn: '',
    notes: '',
    tickets: {},
    logic: 'And',
    combination: 'New',
  };
}

const TEXT_FIELDS = [
  'id',
  'birthDate',
  'firstName',
  'lastName',
  'nickname',
  'email',
  'amountPaid',
  'address',
  'zipCode',
  'city',
  'country',
  'phoneNumber',
  'youthClub',
  'game',
  'checkedInAt',
  'notes',
] as const;
const YES_NO_FIELDS = [
  'superHero',
  'setupHelpMonday',
  'setupHelpTuesday',
  'isAuthorOrDesigner',
  'superGameMaster',
  'financialSupport',
  'isAnnulled',
  'isCheckedIn',
] as const;
const NUMBER_FIELDS = ['categoryId', 'desiredHeroTasks', 'desiredActivities', 'organizerAreaId'] as const;

// Like the previous system search box's script, only the fields that have a value are sent
export function toSearchStep(form: SearchForm): CriteriaSearchStep {
  const criteria: ParticipantCriteria = {};
  const set = criteria as Record<string, unknown>;
  for (const field of TEXT_FIELDS) if (form[field] !== '') set[field] = form[field];
  for (const field of YES_NO_FIELDS) if (form[field] !== '') set[field] = form[field] === 'ja';
  for (const field of NUMBER_FIELDS) if (form[field] !== null) set[field] = form[field];
  if (form.activityLanguages.length > 0) criteria.activityLanguages = form.activityLanguages;
  if (criteria.birthDate !== undefined) criteria.birthDateRange = form.birthDateRange;
  if (form.lodgingRoomId !== null) {
    criteria.lodging = {
      roomId: form.lodgingRoomId,
      ...(form.lodgingNight === null ? {} : { night: form.lodgingNight }),
    };
  }
  // The keys are ticket type ids, so they come in id order
  const tickets = Object.entries(form.tickets)
    .filter(([, choice]) => choice !== '')
    .map(([id, choice]) => ({ ticketTypeId: Number(id), has: choice === 'ja' }));
  if (tickets.length > 0) criteria.tickets = tickets;
  return { criteria, logic: form.logic, combination: form.combination };
}

// The previous system ParticipantController search box ("Søg" on the participant list). Its "Reset" button is left out: in
// The previous system it searches instead of clearing the box (reported 2026-11-11). Its Mad section is left out: Fastasys's food
// is main's model, not the previous system's meal times.
@Component({
  selector: 'app-participant-search-form',
  imports: [
    RadioChoice,
    RadioGroup,
    SharedInput,
    Select,
    SelectChoice,
    Button,
    FormsModule,
    Checkbox,
    Card,
    TranslatePipe,
  ],
  templateUrl: './participant-search-form.html',
  styleUrl: './participant-search-form.scss',
})
export class ParticipantSearchFormComponent {
  public readonly categories = input<ParticipantCategory[]>([]);
  // Sorted by Danish name
  public readonly organizerAreas = input<OrganizerArea[]>([]);
  // In id order (the previous system getAllIndgang)
  public readonly ticketTypes = input<TicketTypeOption[]>([]);
  public readonly lodging = input<ParticipantLodgingSearchOptions | null>(null);
  public readonly searched = output<CriteriaSearchStep>();
  private readonly i18n = inject(TranslationService);
  private readonly shortDay = translatedShortDay(this.i18n);
  protected readonly lodgingNights = computed(() => {
    const format = new Intl.DateTimeFormat(this.i18n.currentLang(), {
      weekday: 'short',
      day: 'numeric',
      month: 'short',
      timeZone: 'UTC',
    });
    return (this.lodging()?.nights ?? []).map(date => ({
      date,
      label: format.format(new Date(date + 'T00:00:00Z')),
    }));
  });

  public readonly form = signal<SearchForm>(newSearchForm());
  public nextTicketId: number | null = null;

  protected setLodgingRoom(roomId: number | null): void {
    this.form.update(form => ({
      ...form,
      lodgingRoomId: roomId,
      lodgingNight: roomId === null ? null : form.lodgingNight,
    }));
  }

  public availableTickets(): TicketTypeOption[] {
    const tickets = this.form().tickets;
    return this.ticketTypes().filter(ticket => !Object.hasOwn(tickets, ticket.id));
  }

  public selectedTickets(): TicketTypeOption[] {
    const tickets = this.form().tickets;
    return this.ticketTypes().filter(ticket => Object.hasOwn(tickets, ticket.id));
  }

  public addTicket(): void {
    const id = this.nextTicketId;
    if (id === null || !this.availableTickets().some(ticket => ticket.id === id)) return;
    this.form.update(form => ({ ...form, tickets: { ...form.tickets, [id]: 'ja' } }));
    this.nextTicketId = null;
  }

  public removeTicket(id: number): void {
    this.form.update(form => ({
      ...form,
      tickets: Object.fromEntries(Object.entries(form.tickets).filter(([key]) => Number(key) !== id)),
    }));
  }

  public readonly birthDateRanges = BIRTH_DATE_RANGES;
  public readonly languages = PARTICIPANT_LANGUAGES;
  public readonly logics = SEARCH_LOGICS;
  public readonly combinations = SEARCH_COMBINATIONS;
  // The text fields, in the order of the previous system search box
  public readonly personalTextFields = [
    'firstName',
    'lastName',
    'nickname',
    'email',
    'amountPaid',
    'address',
    'zipCode',
    'city',
    'country',
    'phoneNumber',
  ] as const;
  public readonly otherTextFields = ['game', 'checkedInAt', 'notes'] as const;
  public readonly yesNoFields: { name: (typeof YES_NO_FIELDS)[number]; label: string }[] = [
    { name: 'superHero', label: 'participants.search.superHero' },
    { name: 'setupHelpMonday', label: 'participants.search.setupHelpMonday' },
    { name: 'setupHelpTuesday', label: 'participants.search.setupHelpTuesday' },
    { name: 'isAuthorOrDesigner', label: 'participants.search.isAuthor' },
    { name: 'superGameMaster', label: 'participants.search.superGameMaster' },
    { name: 'financialSupport', label: 'participants.search.financialSupport' },
    { name: 'isAnnulled', label: 'participants.search.isAnnulled' },
    { name: 'isCheckedIn', label: 'participants.search.isCheckedIn' },
  ];

  public hasLanguage(language: ParticipantLanguage): boolean {
    return this.form().activityLanguages.includes(language);
  }

  public toggleLanguage(language: ParticipantLanguage, checked: boolean): void {
    const form = this.form();
    const others = form.activityLanguages.filter(l => l !== language);
    form.activityLanguages = checked ? [...others, language] : others;
  }

  // "Indgang - Enkelt Ons", or the name alone for a ticket for the whole convention
  public ticketText(type: TicketTypeOption): string {
    return ticketSearchText(type, this.shortDay);
  }

  public submit(): void {
    this.searched.emit(toSearchStep(this.form()));
  }
}
