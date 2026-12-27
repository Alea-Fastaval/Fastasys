import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, output, signal, input, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  BIRTH_DATE_RANGES,
  BirthDateRange,
  CriteriaSearchStep,
  GameOption,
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
  Checkbox,
  Button,
  Select,
  SelectChoice,
} from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { ticketSearchText, translatedShortDay } from '@features/tickets/public-api';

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
  activityId: number | null;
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
    activityId: null,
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
const NUMBER_FIELDS = ['categoryId', 'desiredHeroTasks', 'desiredActivities', 'organizerAreaId', 'activityId'] as const;

// Like the previous system search box's script, only the fields that have a value are sent
export function toSearchStep(form: SearchForm): CriteriaSearchStep {
  const criteria: ParticipantCriteria = {};
  const set = criteria as Record<string, unknown>;
  for (const field of TEXT_FIELDS) if (form[field]?.trim()) set[field] = form[field];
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

const contactCriteria: readonly (keyof ParticipantCriteria)[] = [
  'id',
  'birthDate',
  'categoryId',
  'firstName',
  'lastName',
  'nickname',
  'email',
  'address',
  'zipCode',
  'city',
  'country',
  'phoneNumber',
  'youthClub',
  'isAnnulled',
  'checkedInAt',
  'isCheckedIn',
];

const roleCriteria: readonly (keyof ParticipantCriteria)[] = [
  'activityLanguages',
  'superHero',
  'desiredHeroTasks',
  'setupHelpMonday',
  'setupHelpTuesday',
  'isAuthorOrDesigner',
  'desiredActivities',
  'superGameMaster',
  'organizerAreaId',
];

export function activityOptionLabel(activity: GameOption, lang: 'da' | 'en'): string {
  const [preferred, alternate] =
    lang === 'da' ? [activity.title, activity.titleEnglish] : [activity.titleEnglish, activity.title];
  return preferred && alternate && preferred !== alternate
    ? preferred + ' (' + alternate + ')'
    : preferred || alternate || '#' + activity.id;
}

export function filterCounts(criteria: ParticipantCriteria) {
  const count = (fields: readonly (keyof ParticipantCriteria)[]) =>
    fields.filter(field => Object.hasOwn(criteria, field)).length;
  return {
    contact: count(contactCriteria),
    role: count(roleCriteria),
    practical: count(['amountPaid', 'financialSupport', 'notes', 'lodging']) + (criteria.tickets?.length ?? 0),
  };
}

function formFromSearch(step: CriteriaSearchStep | null): SearchForm {
  const form = newSearchForm();
  if (!step) return form;
  const criteria = step.criteria;
  for (const field of TEXT_FIELDS) form[field] = criteria[field] ?? form[field];
  for (const field of NUMBER_FIELDS) form[field] = criteria[field] ?? form[field];
  for (const field of YES_NO_FIELDS) {
    if (criteria[field] !== undefined) form[field] = criteria[field] ? 'ja' : 'nej';
  }
  form.birthDateRange = criteria.birthDateRange ?? form.birthDateRange;
  form.activityLanguages = [...(criteria.activityLanguages ?? [])];
  form.tickets = Object.fromEntries(
    (criteria.tickets ?? []).map(ticket => [ticket.ticketTypeId, ticket.has ? 'ja' : 'nej']),
  );
  form.lodgingRoomId = criteria.lodging?.roomId ?? null;
  form.lodgingNight = criteria.lodging?.night ?? null;
  form.logic = step.logic;
  return form;
}

@Component({
  selector: 'app-participant-search-form',
  imports: [
    NgTemplateOutlet,
    RadioChoice,
    RadioGroup,
    SharedInput,
    Select,
    SelectChoice,
    Button,
    FormsModule,
    Checkbox,
    TranslatePipe,
  ],
  templateUrl: './participant-search-form.html',
  styleUrl: './participant-search-form.scss',
})
export class ParticipantSearchFormComponent implements OnInit {
  public readonly categories = input<ParticipantCategory[]>([]);
  // Sorted by Danish name
  public readonly organizerAreas = input<OrganizerArea[]>([]);
  public readonly activities = input<GameOption[] | null>(null);
  public readonly initialSearch = input<CriteriaSearchStep | null>(null);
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

  protected readonly activityOptions = computed(() => {
    const lang = this.i18n.currentLang();
    return (this.activities() ?? [])
      .map(item => ({ value: item.id, label: activityOptionLabel(item, lang) }))
      .sort((a, b) => a.label.localeCompare(b.label, lang));
  });

  public readonly form = signal<SearchForm>(newSearchForm());
  protected readonly counts = computed(() => filterCounts(toSearchStep(this.form()).criteria));

  ngOnInit(): void {
    this.form.set(formFromSearch(this.initialSearch()));
  }

  public change<K extends keyof SearchForm>(name: K, value: SearchForm[K]): void {
    this.form.update(form => ({ ...form, [name]: value }));
  }

  public reset(): void {
    this.form.set(newSearchForm());
    this.nextTicketId = null;
  }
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

  protected updateTicket(id: number, choice: YesNoChoice): void {
    this.change('tickets', { ...this.form().tickets, [id]: choice });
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
    'address',
    'zipCode',
    'city',
    'country',
    'phoneNumber',
  ] as const;
  protected readonly contactFields = ['id', ...this.personalTextFields, 'checkedInAt', 'youthClub'] as const;
  protected readonly contactBooleans = ['isAnnulled', 'isCheckedIn'];
  protected readonly roleBooleans = [
    'superHero',
    'setupHelpMonday',
    'setupHelpTuesday',
    'isAuthorOrDesigner',
    'superGameMaster',
  ];
  protected readonly practicalBooleans = ['financialSupport'];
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
    const others = this.form().activityLanguages.filter(l => l !== language);
    this.change('activityLanguages', checked ? [...others, language] : others);
  }

  // "Indgang - Enkelt Ons", or the name alone for a ticket for the whole convention
  public ticketText(type: TicketTypeOption): string {
    return ticketSearchText(type, this.shortDay);
  }

  public submit(): void {
    this.searched.emit(toSearchStep(this.form()));
  }
}
