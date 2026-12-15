// What a ticket type (the previous system indgang) is. The previous system worked it out from words in the name; here it is a field
// (agreed 2026-11-24). The signup's kinds came with the signup (agreed 2026-12-06): the junior, junior reserve and
// parent entrances, and the extras it sells once each.
export const TICKET_KINDS = [
  'Entrance',
  'Sleeping',
  'AleaMembership',
  'Other',
  'Junior',
  'JuniorReserve',
  'Parent',
  'Mattress',
  'TicketFee',
  'Bus',
  'Party',
  'RichUncle',
  'SecretUncle',
  'BankFee',
] as const;
export type TicketKind = (typeof TICKET_KINDS)[number];

export interface TicketCategory {
  id: number;
  nameDa: string;
  nameEn: string;
  isArchived: boolean;
  ticketCount: number;
}

// The kinds the previous system counted as entrances ("Indgang" in the name): Indgang line, Indgang headings in the statistics
export const ENTRANCE_KINDS: readonly TicketKind[] = ['Entrance', 'Junior', 'JuniorReserve', 'Parent'];

// The age a type is for (Child below 15, Young below 21, else Adult, at the convention's start). The signup prefers a
// type for the participant's own group over one for All.
export const TICKET_AGE_GROUPS = ['All', 'Child', 'Young', 'Adult'] as const;
export type TicketAgeGroup = (typeof TICKET_AGE_GROUPS)[number];

// A ticket type with the number of participants who have it (the previous system "Antal solgt")
export interface TicketType {
  id: number;
  name: string;
  // Whole DKK
  price: number;
  // "yyyy-mm-dd": one of the convention's days (the previous system start; only the day is kept). A partout type gets the first
  // day; the pages show "Partout" for it.
  day: string;
  kind: TicketKind;
  // "Partout": for the whole convention, not only for day
  isAllConvention: boolean;
  // Who the signup gives the type to. Only entrance and sleep tickets use the age group and the Alea/organizer ticks,
  // and only sleep tickets FastaFamily; the API stores the defaults for the other kinds.
  ageGroup: TicketAgeGroup;
  isForAleaMembers: boolean;
  isForOrganizers: boolean;
  isFastaFamily: boolean;
  // "Kan vælges i tilmeldingen"
  isOfferedInSignup: boolean;
  soldCount: number;
  ticketCategoryId?: number | null;
}

// The fields of the create and edit form
export interface TicketTypeFieldsDto {
  name: string;
  price: number | null;
  // null for a partout type: the API gives it the convention's first day
  day: string | null;
  kind: TicketKind | null;
  ticketCategoryId?: number | null;
  isAllConvention: boolean;
  ageGroup: TicketAgeGroup;
  isForAleaMembers: boolean;
  isForOrganizers: boolean;
  isFastaFamily: boolean;
  isOfferedInSignup: boolean;
}

export type CreateTicketTypeDto = TicketTypeFieldsDto;
export type UpdateTicketTypeDto = TicketTypeFieldsDto;

// One heading of the statistics page: the ticket types with the same name. The heading is the name, with the kind of
// the first type under it.
export interface TicketStatsGroup {
  name: string;
  kind: TicketKind;
  isAllConvention: boolean;
  types: TicketStatsType[];
}

// One type under a heading, with how many participants have it
export interface TicketStatsType {
  id: number;
  day: string;
  kind: TicketKind;
  isAllConvention: boolean;
  count: number;
}

// A ticket type in a select or a list: the participant's ticket editor and the search box's Indgang section
export interface TicketTypeOption {
  id: number;
  name: string;
  day: string;
  kind: TicketKind;
  isAllConvention: boolean;
}

// The Indgang part of the previous system's "Rediger indgang, mad og wear": the participant's tickets and every ticket type
export interface ParticipantTickets {
  participantId: number;
  tickets: TicketTypeOption[];
  ticketTypes: TicketTypeOption[];
}

export interface UpdateParticipantTicketsDto {
  ticketTypeIds: number[];
}

// One row of the search box's Indgang section: "ja" (has) or "nej" (hasn't)
export interface TicketChoice {
  ticketTypeId: number;
  has: boolean;
}
