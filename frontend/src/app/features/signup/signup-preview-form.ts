import type { JsonObject, JsonValue, SignupTexts } from '@shared/types/signup.types';
import { pronounValue, toPronounChoice } from '@features/participants/public-api';
import type {
  SignupLanguage,
  SignupActivity,
  SignupRun,
  SignupJuniorGroup,
  SignupFoodServing,
  SignupWearItem,
  SignupDraft,
} from './participant-signup-api';

export interface PreviewField {
  id: string;
  type: string;
  text: JsonValue;
  data: JsonObject;
  options: { value: string; text: JsonValue; data: JsonObject }[];
  detail?: string;
  foodDescriptions?: { name: JsonValue; description: JsonValue }[];
  activityDay?: string;
  activityType?: SignupActivity['type'];
  activityMinAge?: number | null;
  activityMaxAge?: number | null;
  activityGmLanguage?: SignupActivity['gameMasterLanguage'];
  activityDescription?: JsonValue;
  activityWarnings?: JsonValue;
  activityBlocks?: { startsAt: string; endsAt: string; day: string }[];
  juniorGroup?: boolean;
  activityDerivedCapacity?: boolean;
  activityCandidateWindows?: { startsAt: string; endsAt: string }[];
}
export interface PreviewSection {
  data: JsonObject;
  module: string;
  fields: PreviewField[];
}
export interface PreviewPage {
  key: string;
  data: JsonObject;
  sections: PreviewSection[];
}
export const lodgingKinds = ['regular', 'sober', 'youth', 'organizer', 'family'] as const;
export type LodgingKind = (typeof lodgingKinds)[number];
export interface LodgingCard {
  kind: LodgingKind;
  field: PreviewField;
  index: number;
  description: PreviewField | undefined;
}

export function isSleepingTicket(field: PreviewField): boolean {
  return field.type === 'checkbox' && /^sleeping:(?:partout|[1-9]\d*)$/.test(field.id);
}

export function lodgingCards(page: string, section: PreviewSection): LodgingCard[] {
  if (page !== 'entry') return [];
  return section.fields.flatMap((field, index) => {
    const kind = lodgingKinds.find(key => field.id === 'sleeping_area:' + key);
    if (!kind || field.type !== 'checkbox') return [];
    const previous = section.fields[index - 1];
    // The standard editor puts a marked heading and information immediately before each area.
    const description =
      previous?.type === 'paragraph' &&
      ['da', 'en'].some(lang =>
        /^\[b\].*\[\/b\]\s*\n/i.test(str(asObject(previous.text)?.[lang]) || str(previous.text)),
      )
        ? previous
        : undefined;
    return [{ kind, field, index, description }];
  });
}

export type PreviewDraft = Record<string, Record<string, string>>;

const inputs = new Set([
  'text_input',
  'text_area',
  'checkbox',
  'date',
  'telephone',
  'email',
  'radio',
  'select',
  'pronouns',
]);
const providedModules = new Set(['hero', 'activities', 'food', 'wear', 'pronouns', 'submit']);
const asObject = (value: JsonValue | undefined): JsonObject | undefined =>
  value !== null && typeof value === 'object' && !Array.isArray(value) ? value : undefined;
const list = (value: JsonValue | undefined): JsonObject[] =>
  Array.isArray(value) ? value.map(asObject).filter((x): x is JsonObject => x !== undefined) : [];
const str = (value: JsonValue | undefined) =>
  typeof value === 'boolean' || typeof value === 'number' || typeof value === 'string' ? String(value) : '';
export const flag = (value: JsonValue | undefined) => value === true || value === 'true';
export const checked = (value: string | undefined) => !!value && !['off', '0', 'false'].includes(value);
const ids = (value: JsonValue | undefined): string[] =>
  Array.isArray(value)
    ? value.filter((id): id is string => typeof id === 'string')
    : typeof value === 'string'
      ? [value]
      : [];
export const isInput = (field: PreviewField) => !!field.id && inputs.has(field.type);
export const unsupported = (module: string) => !!module && !providedModules.has(module);

export function translated(value: JsonValue | undefined, lang: SignupLanguage): string {
  const values = asObject(value);
  return str(values?.[lang] || values?.[lang === 'da' ? 'en' : 'da'] || value)
    .replace(/\[\/?(?:b|i|u|email)\]/gi, '')
    .trim();
}

function field(data: JsonObject): PreviewField {
  const options = list(data['options']).map(item => ({
    value: str(item['value']),
    text: item['text'] ?? null,
    data: item,
  }));
  const range = data['type'] === 'select' ? asObject(data['range']) : undefined;
  if (range) {
    const start = range['start'];
    const end = range['end'];
    const step = range['step'] ?? 1;
    // The server accepts explicit options followed by the configured inclusive integer range.
    // Keep an explicit option's translated label and rules when a range contains the same value.
    if (
      typeof start === 'number' &&
      typeof end === 'number' &&
      typeof step === 'number' &&
      Number.isInteger(start) &&
      Number.isInteger(end) &&
      Number.isInteger(step) &&
      start >= -2147483648 &&
      end <= 2147483647 &&
      step > 0 &&
      step <= 2147483647 &&
      end >= start &&
      Math.floor((end - start) / step) < 10000
    ) {
      const explicit = new Set(options.map(option => option.value));
      for (let number = start; number <= end; number += step) {
        const value = String(number);
        if (!explicit.has(value)) options.push({ value, text: value, data: {} });
      }
    }
  }
  return {
    id: str(data['infosys_id']),
    type: str(data['type']),
    text: data['text'] ?? null,
    data,
    options,
  };
}

interface PreviewCatalogues {
  food?: SignupFoodServing[];
  activityConfig?: JsonObject;
  juniorGroups?: SignupJuniorGroup[];
}

export function configuredModule(pages: { data: JsonObject }[], module: string): boolean {
  return pages.some(page => list(page.data['sections']).some(section => section['module'] === module));
}

function activityOptions(
  activity: SignupActivity,
  playerSignups: number,
  maxSignups: number,
  lang: SignupLanguage,
  config: JsonObject | undefined,
): JsonObject[] {
  const choices = asObject(config?.['choices']);
  const priorityLabels = asObject(choices?.['prio'])?.[lang];
  // The number and numbering come from the server configuration, not a local fixed count.
  const priorities = Array.isArray(priorityLabels)
    ? priorityLabels.map((_, index) => ({
        value: String(index + 1),
        activity_player_priority: true,
        text: { da: index + 1 + '. prioritet', en: 'Priority ' + (index + 1) },
      }))
    : [];
  // Match server rules: full runs and activities without player places only accept GM wishes.
  const gameMasterOnly =
    (maxSignups > 0 && playerSignups >= maxSignups) || (maxSignups === 0 && activity.maxPlayersPerTeam === 0);
  const playerChoices = gameMasterOnly ? priorities.map(priority => ({ ...priority, disabled: true })) : priorities;
  if (!activity.hasGameMasters || priorities.length === 0) return playerChoices;

  const boardGame = activity.type === 'BoardGame';
  const role = boardGame ? { da: 'Regelformidler', en: 'Rules facilitator' } : { da: 'Spilleder', en: 'Game master' };
  return [
    ...playerChoices,
    { value: String(priorities.length + 1), text: role },
    {
      value: String(priorities.length + 2),
      activity_combined_role: true,
      text: { da: role.da + ' og 1. prioritet', en: role.en + ' and priority 1' },
      disabled: gameMasterOnly,
    },
  ];
}

const mealNames = {
  Breakfast: { da: 'Morgenmad', en: 'Breakfast' },
  Lunch: { da: 'Frokost', en: 'Lunch' },
  Dinner: { da: 'Aftensmad', en: 'Dinner' },
};

export function dayLabel(day: string, lang: SignupLanguage): string {
  const date = new Date(day + 'T12:00:00Z');
  return isNaN(date.valueOf())
    ? day
    : new Intl.DateTimeFormat(lang === 'da' ? 'da-DK' : 'en-GB', {
        timeZone: 'Europe/Copenhagen',
        weekday: 'long',
        day: 'numeric',
        month: 'long',
      }).format(date);
}

// A limited preview, not a replacement for the production signup module implementations.
// Match SignupPublicContent.ConventionDay: Copenhagen local date, minus one day before the configured cutoff.
function activityBlockDay(startsAt: string, cutoff: JsonValue | undefined, fallback: string): string {
  const start = new Date(startsAt);
  if (!Number.isFinite(start.valueOf())) return fallback;
  const parts = new Intl.DateTimeFormat('en-GB', {
    timeZone: 'Europe/Copenhagen',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(start);
  const get = (type: Intl.DateTimeFormatPartTypes) => parts.find(part => part.type === type)?.value ?? '';
  const day = new Date(Date.UTC(Number(get('year')), Number(get('month')) - 1, Number(get('day'))));
  const cut =
    typeof cutoff === 'number' && Number.isInteger(cutoff)
      ? cutoff
      : typeof cutoff === 'string' && /^\d+$/.test(cutoff)
        ? Number(cutoff)
        : 0;
  if (Number(get('hour')) < cut) day.setUTCDate(day.getUTCDate() - 1);
  return day.toISOString().slice(0, 10);
}

// Reserve the relevant Junior programme's envelope per convention day for ordinary Junior Plus
// choices only. Actual Junior team allocation and conflict checks continue using the real windows.
export function juniorProgrammeEnvelopes(
  candidates: readonly { startsAt: string; endsAt: string }[],
  cutoff: JsonValue | undefined,
): { start: number; end: number }[] {
  const windows = candidates.flatMap(candidate => {
    const start = Date.parse(candidate.startsAt);
    const end = Date.parse(candidate.endsAt);
    if (!Number.isFinite(start) || !Number.isFinite(end) || start >= end) return [];
    return [
      {
        start,
        end,
        firstDay: activityBlockDay(new Date(start).toISOString(), cutoff, ''),
        lastDay: activityBlockDay(new Date(end - 1).toISOString(), cutoff, ''),
      },
    ];
  });
  // A crossing window participates on each boundary day. Any fully covered intermediate day
  // is already occupied by that actual window, so no unbounded date iteration is needed.
  return [...new Set(windows.flatMap(window => [window.firstDay, window.lastDay]))].map(day => {
    const relevant = windows.filter(window => window.firstDay <= day && window.lastDay >= day);
    return {
      start: Math.min(...relevant.map(window => window.start)),
      end: Math.max(...relevant.map(window => window.end)),
    };
  });
}

export function makePage(
  key: string,
  data: JsonObject,
  activities: SignupActivity[],
  runs: SignupRun[],
  hero: JsonObject,
  dates: readonly string[],
  lang: SignupLanguage,
  config: JsonObject = {},
  catalogues: PreviewCatalogues = {},
): PreviewPage {
  const formatter = new Intl.DateTimeFormat(lang === 'da' ? 'da-DK' : 'en-GB', {
    timeZone: 'Europe/Copenhagen',
    weekday: 'short',
    hour: '2-digit',
    minute: '2-digit',
  });
  const activityFormatter = new Intl.DateTimeFormat(lang === 'da' ? 'da-DK' : 'en-GB', {
    timeZone: 'Europe/Copenhagen',
    weekday: 'short',
    day: 'numeric',
    month: 'short',
    hour: '2-digit',
    minute: '2-digit',
  });
  const activityById = new Map(activities.filter(item => item.canSignUp).map(x => [x.id, x]));
  return {
    key,
    data,
    sections: list(data['sections']).map(section => {
      const module = str(section['module']);
      const fields = list(section['items']).map(item => {
        const input = field(item);
        const disabledItems = ids(data['disabled_items']);
        const disabledOptions = ids(asObject(data['disabled_options'])?.[input.id]);
        if (disabledItems.includes(input.id)) input.data = { ...input.data, disabled: true };
        input.options = input.options.map(option =>
          disabledOptions.includes(option.value) ? { ...option, data: { ...option.data, disabled: true } } : option,
        );
        const autocomplete = asObject(item['autocomplete']);
        const source = str(autocomplete?.['list']);
        if (
          autocomplete?.['mode'] === 'exhaustive' &&
          ['countries', 'organizer_categories', 'game_titles'].includes(source)
        ) {
          // The API is keyed by country code or numeric catalogue id. Display translated labels,
          // but never send a label typed by the participant in place of its canonical value.
          const valueKey = source === 'countries' ? 'code' : 'id';
          const values = asObject(asObject(config['autocomplete'])?.[source]);
          input.type = 'select';
          input.options = Object.values(values ?? {})
            .flatMap(raw => {
              const option = asObject(raw);
              const value = str(option?.[valueKey]);
              return option && value
                ? [{ value, text: option, data: { disabled: disabledOptions.includes(value) } }]
                : [];
            })
            .sort((a, b) => translated(a.text, lang).localeCompare(translated(b.text, lang), lang));
        }
        return input;
      });
      if (module === 'pronouns') {
        fields.push(
          field({
            infosys_id: 'pronouns',
            type: 'pronouns',
            required: true,
            text: { da: 'Pronomener', en: 'Pronouns' },
          }),
        );
      } else if (module === 'activities') {
        for (const run of [...runs].sort((a, b) => a.startsAt.localeCompare(b.startsAt) || a.id - b.id)) {
          const activity = activityById.get(run.activityId);
          if (!activity) continue;
          const blocks = [run, ...(run.additionalBlocks ?? [])];
          const times = blocks
            .map(block => [new Date(block.startsAt), new Date(block.endsAt)] as const)
            .filter(([start, end]) => !isNaN(start.valueOf()) && !isNaN(end.valueOf()))
            .map(([start, end]) => activityFormatter.formatRange(start, end));
          fields.push({
            ...field({
              infosys_id: 'activity:' + run.id,
              no_submit_empty: true,
              type: 'select',
              text: { ...activity.title },
              options: activityOptions(
                activity,
                run.playerSignups,
                activity.maxSignups,
                lang,
                catalogues.activityConfig,
              ),
            }),
            detail: times.join(' · '),
            activityDay: run.day,
            activityType: activity.type,
            activityMinAge: activity.minAge,
            activityMaxAge: activity.maxAge,
            activityGmLanguage: activity.gameMasterLanguage,
            activityDescription: activity.description ? { ...activity.description } : null,
            activityWarnings: activity.contentWarnings ? { ...activity.contentWarnings } : null,
            activityBlocks: blocks.map(({ startsAt, endsAt }, index) => ({
              startsAt,
              endsAt,
              day:
                index === 0 ? run.day : activityBlockDay(startsAt, catalogues.activityConfig?.['day_cutoff'], run.day),
            })),
          });
        }
        for (const group of catalogues.juniorGroups ?? []) {
          const activity = activityById.get(group.activityId);
          if (!activity || activity.type !== 'Junior') continue;
          const windows = group.candidateWindows.filter(
            window =>
              Number.isFinite(Date.parse(window.startsAt)) && Date.parse(window.startsAt) < Date.parse(window.endsAt),
          );
          const envelope =
            group.capacityDerived && windows.length
              ? [
                  {
                    startsAt: new Date(Math.min(...windows.map(window => Date.parse(window.startsAt)))).toISOString(),
                    endsAt: new Date(Math.max(...windows.map(window => Date.parse(window.endsAt)))).toISOString(),
                    day: group.day,
                  },
                ]
              : undefined;
          fields.push({
            ...field({
              infosys_id: 'activity-group:' + group.id,
              no_submit_empty: true,
              type: 'select',
              text: { ...activity.title },
              options: activityOptions(
                activity,
                group.playerSignups,
                group.maxPlayerWishes,
                lang,
                catalogues.activityConfig,
              ),
            }),
            detail:
              dayLabel(group.day, lang) + (lang === 'da' ? ' · Tid tildeles af Junior' : ' · Time assigned by Junior'),
            activityDay: group.day,
            activityType: activity.type,
            activityMinAge: activity.minAge,
            activityMaxAge: activity.maxAge,
            activityGmLanguage: activity.gameMasterLanguage,
            activityDescription: activity.description ? { ...activity.description } : null,
            activityWarnings: activity.contentWarnings ? { ...activity.contentWarnings } : null,
            juniorGroup: true,
            activityDerivedCapacity: group.capacityDerived,
            activityBlocks: envelope,
            activityCandidateWindows: group.candidateWindows,
          });
        }
      } else if (module === 'food') {
        for (const serving of catalogues.food ?? []) {
          const label = mealNames[serving.mealPeriod];
          const start = new Date(serving.startsAt);
          const end = new Date(serving.endsAt);
          const validTimes = !isNaN(start.valueOf()) && !isNaN(end.valueOf());
          fields.push({
            ...field({
              infosys_id: 'food:' + serving.id,
              type: 'select',
              no_submit_empty: true,
              text: {
                da: dayLabel(serving.date, 'da') + ' – ' + label.da,
                en: dayLabel(serving.date, 'en') + ' – ' + label.en,
              },
              options: serving.foodTypes.map(food => ({ value: String(food.id), text: { ...food.name } })),
            }),
            detail: validTimes ? formatter.formatRange(start, end) : undefined,
            foodDescriptions: serving.foodTypes.flatMap(food =>
              food.description?.da || food.description?.en
                ? [{ name: { ...food.name }, description: { ...food.description } }]
                : [],
            ),
          });
        }
      } else if (module === 'hero') {
        for (const [index, day] of dates.entries()) {
          for (const slot of list(hero['times'])) {
            if (slot['infosys_id'] && index >= Number(slot['skip'] ?? 0)) {
              fields.push({
                ...field({
                  infosys_id: 'hero:' + day + '-' + str(slot['infosys_id']),
                  type: 'checkbox',
                  text: slot['text'] ?? slot['infosys_id'],
                }),
                detail: dayLabel(day, lang),
              });
            }
          }
        }
      }
      return { data: section, module, fields };
    }),
  };
}

export function conventionDays(first: string | null, last: string | null): string[] {
  if (!first || !last || !/^\d{4}-\d{2}-\d{2}$/.test(first) || !/^\d{4}-\d{2}-\d{2}$/.test(last)) return [];
  const day = new Date(first + 'T12:00:00Z');
  const end = new Date(last + 'T12:00:00Z');
  const dates: string[] = [];
  while (day <= end && dates.length < 31) {
    dates.push(day.toISOString().slice(0, 10));
    day.setUTCDate(day.getUTCDate() + 1);
  }
  return dates;
}

export function draftFrom(pages: PreviewPage[], previous?: JsonObject): PreviewDraft {
  return Object.fromEntries(
    pages.map(page => [
      page.key,
      Object.fromEntries(
        page.sections.flatMap(section =>
          section.fields
            .filter(isInput)
            .map(item => [
              item.id,
              item.id === 'gdpr_accept'
                ? ''
                : str(previous?.[item.id] ?? item.options.find(option => flag(option.data['default']))?.value),
            ]),
        ),
      ),
    ]),
  );
}

// Preserve each user choice, except for alternatives that the loaded configuration
// explicitly declares mutually exclusive (for example a festival pass and day tickets).
export function updateDraft(
  pages: PreviewPage[],
  draft: PreviewDraft,
  page: string,
  id: string,
  value: string,
): PreviewDraft {
  let next = { ...draft, [page]: { ...draft[page], [id]: value } };
  const fields = pages.flatMap(p => p.sections.flatMap(section => section.fields.map(item => ({ page: p.key, item }))));
  const changed = fields.find(entry => entry.page === page && entry.item.id === id)?.item;
  if (changed?.type !== 'checkbox' || !checked(value)) return next;
  const excludes = ids(changed.data['excludes']);
  for (const other of fields) {
    if (
      other.item.type !== 'checkbox' ||
      other.item.id === id ||
      (!excludes.includes(other.item.id) && !ids(other.item.data['excludes']).includes(id)) ||
      !checked(next[other.page]?.[other.item.id])
    )
      continue;
    next = { ...next, [other.page]: { ...next[other.page], [other.item.id]: 'off' } };
  }
  return next;
}

export interface WearOrderDraft {
  key: number;
  wearId: number;
  variant: number | null;
  amount: number;
  attributes: Record<string, number>;
  issued?: { id: number; name: SignupTexts; attributeNames: SignupTexts[]; attributeIds: number[]; unitPrice: number };
}

export function prefillWearOrders(
  value: JsonValue | undefined,
  items: SignupWearItem[],
): {
  orders: WearOrderDraft[];
  unavailable: boolean;
} {
  if (value === undefined || value === null) return { orders: [], unavailable: false };
  if (!Array.isArray(value)) return { orders: [], unavailable: true };
  const orders: WearOrderDraft[] = [];
  let unavailable = false;
  value.forEach((entry, index) => {
    const row = asObject(entry);
    const item = items.find(item => item.id === Number(row?.['wear_id']));
    const amount = Number(row?.['amount']);
    const attributes = Object.fromEntries(
      Object.entries(asObject(row?.['attributes']) ?? {}).map(([kind, id]) => [kind.toLowerCase(), Number(id)]),
    );
    if (row?.['is_received'] === true) {
      const id = Number(row['id']);
      const wearId = Number(row['wear_id']);
      const unitPrice = Number(row['price']);
      const texts = (value: JsonValue | undefined): SignupTexts | null => {
        const names = asObject(value);
        return typeof names?.['da'] === 'string' && typeof names?.['en'] === 'string'
          ? { da: names['da'], en: names['en'] }
          : null;
      };
      const name = texts(row['name']);
      const attributeNames = Array.isArray(row['attribute_names']) ? row['attribute_names'].map(texts) : null;
      const attributeIds = Array.isArray(row['attribute_ids']) ? row['attribute_ids'].map(Number) : null;
      if (
        !Number.isInteger(id) ||
        id < 1 ||
        !Number.isInteger(wearId) ||
        wearId < 1 ||
        !Number.isInteger(amount) ||
        amount < 1 ||
        !Number.isFinite(unitPrice) ||
        unitPrice < 0 ||
        !name ||
        !attributeNames ||
        !attributeIds ||
        attributeIds.length !== attributeNames.length ||
        attributeIds.some(value => !Number.isInteger(value) || value < 1) ||
        attributeNames.some(name => name === null) ||
        Object.values(attributes).some(value => !Number.isInteger(value) || value < 1)
      ) {
        unavailable = true;
        return;
      }
      // A fulfilled order remains visible even if its product, size or category is no longer offered.
      orders.push({
        key: index + 1,
        wearId,
        variant: null,
        amount,
        attributes,
        issued: { id, name, attributeNames: attributeNames.filter(name => name !== null), attributeIds, unitPrice },
      });
      return;
    }
    if (!item || !Number.isInteger(amount) || amount < 1) {
      unavailable = true;
      return;
    }
    const variant = item.variants.find(
      v =>
        v.kinds.length === Object.keys(attributes).length &&
        v.kinds.every(k => k.attributes.some(a => a.id === attributes[k.kind.toLowerCase()])),
    );
    if (item.variants.length ? !variant : Object.keys(attributes).length !== 0) {
      unavailable = true;
      return;
    }
    orders.push({ key: index + 1, wearId: item.id, variant: variant?.variant ?? null, amount, attributes });
  });
  return { orders, unavailable };
}

// The signup form's stable values and category ids correspond to SignupEngine.CategoryByValue.
// This is a catalogue presentation hint only; the server still validates eligibility and price at review.
const regularWearCategory = 1;
const wearCategoryIds = new Map([
  ['Deltager', regularWearCategory],
  ['Arrangør', 2],
  ['Juniordeltager', 3],
  ['Forælder', 4],
]);

export function signupParticipantType(pages: PreviewPage[], context: PreviewRuleContext): string {
  const submitted = Object.values(payload(pages, context)).find(page => Object.hasOwn(page, 'participant'));
  return str(submitted?.['participant'] ?? context.previous['participant']);
}

export function signupWearCategory(pages: PreviewPage[], context: PreviewRuleContext): number | undefined {
  return (
    wearCategoryIds.get(signupParticipantType(pages, context)) ??
    wearCategoryIds.get(str(context.previous['participant']))
  );
}

// Match SignupPublicContent.NumberOf: whole numbers and legacy strings of digits.
export function juniorMinimum(config: JsonObject): number {
  const value = config['junior_min'];
  const count = typeof value === 'string' && /^\d+$/.test(value) ? Number(value) : value;
  return typeof count === 'number' && Number.isInteger(count) && count > 0 && count <= 2147483647 ? count : 0;
}

export function signupWearPrice(item: SignupWearItem, category: number | undefined): number | undefined {
  if (category === undefined) return undefined;
  return (
    item.prices.find(price => price.participantCategoryId === category)?.price ??
    item.prices.find(price => price.participantCategoryId === regularWearCategory)?.price
  );
}

export interface PreviewRuleContext {
  draft: PreviewDraft;
  previous: JsonObject;
  config: JsonObject;
  start: string | null;
  wearOrders?: WearOrderDraft[];
}

// Full calendar years, like ParticipantRules.AgeOn; comparing ISO calendar dates avoids timezone drift.
export function signupAgeOn(
  birth: string | null | undefined,
  reference: string | null | undefined,
): number | undefined {
  const validDate = (date: string | null | undefined): date is string =>
    !!date &&
    /^\d{4}-\d{2}-\d{2}$/.test(date) &&
    Number.isFinite(Date.parse(date)) &&
    new Date(date).toISOString().slice(0, 10) === date;
  if (!validDate(birth) || !validDate(reference) || birth > reference) return undefined;
  return Number(reference.slice(0, 4)) - Number(birth.slice(0, 4)) - Number(reference.slice(5) < birth.slice(5));
}

export function childLodgingPolicy(context: PreviewRuleContext): boolean {
  const birth = Object.values(context.draft).find(data => Object.hasOwn(data, 'birthdate'))?.['birthdate'];
  const age = signupAgeOn(birth, context.start);
  return age !== undefined && age < Number(context.config['age_kid'] ?? 0);
}

function applyRules(
  rules: JsonValue | undefined,
  initial: JsonValue,
  context: PreviewRuleContext,
  ownId?: string,
): JsonValue {
  const valueOf = (id: string) => Object.values(context.draft).find(data => Object.hasOwn(data, id))?.[id];
  const birth = valueOf('birthdate') ?? '';
  const age = signupAgeOn(birth, context.start) ?? 0;
  let result = initial;
  const singleRule = asObject(rules);
  for (const rule of Array.isArray(rules) ? list(rules) : singleRule ? [singleRule] : []) {
    const status = rule['status'] ?? true;
    const input = str(rule['input']);
    const type = str(rule['type']);
    if (type === 'default') {
      result = status;
      continue;
    }
    if (type === 'checkbox') {
      if (checked(ownId === input ? str(context.previous[input]) : valueOf(input))) result = status;
      continue;
    }
    const left =
      type === 'field_compare'
        ? valueOf(input)
        : type === 'config'
          ? context.config[str(rule['config'])]
          : type === 'age'
            ? age
            : undefined;
    const reference = str(rule['value']);
    const right = reference.startsWith('config.') ? context.config[reference.slice(7)] : rule['value'];
    const equal =
      left === right ||
      (left != null &&
        right != null &&
        typeof left !== 'object' &&
        typeof right !== 'object' &&
        (typeof left !== 'string' || typeof right !== 'string') &&
        Number(left) === Number(right));
    const a = Number(left);
    const b = Number(right);
    if (
      { equals: equal, not_equals: !equal, greater: a > b, greater_equal: a >= b, less: a < b, less_equal: a <= b }[
        str(rule['compare'])
      ]
    )
      result = status;
  }
  return result;
}

export function display(data: JsonObject, context: PreviewRuleContext, ownId?: string): JsonValue {
  const status = flag(data['disabled']) ? 'disabled' : applyRules(data['display_logic'], 'normal', context, ownId);
  if (
    status !== 'hidden' &&
    ownId === 'sleeping_area:organizer' &&
    (Object.values(context.draft).find(data => Object.hasOwn(data, 'participant'))?.['participant'] ??
      context.previous['participant']) !== 'Arrangør'
  )
    return 'disabled';
  if (
    status !== 'hidden' &&
    ownId !== undefined &&
    childLodgingPolicy(context) &&
    lodgingKinds.some(kind => kind !== 'family' && ownId === 'sleeping_area:' + kind)
  )
    return 'disabled';
  return status;
}

export function required(item: PreviewField, context: PreviewRuleContext): boolean {
  const conditional = applyRules(item.data['required_if'], false, context);
  return (
    flag(item.data['required']) ||
    display(item.data, context, item.id) === 'required' ||
    conditional === true ||
    conditional === 'required'
  );
}

export function optionStatus(
  option: PreviewField['options'][number],
  field: PreviewField,
  context: PreviewRuleContext,
): JsonValue {
  const status = display(option.data, context);
  // A derived group keeps existing player wishes even after its real capacity falls.
  // Existing players may change priority, but the exception never adds a new role.
  if (status === 'disabled' && field.activityDerivedCapacity && flag(option.data['activity_player_priority'])) {
    const previous = field.options.find(candidate => candidate.value === str(context.previous[field.id]));
    if (previous && (flag(previous.data['activity_player_priority']) || flag(previous.data['activity_combined_role'])))
      return 'normal';
  }
  // The server explicitly lets an existing signup keep its previously selected option.
  return (status === 'disabled' || status === 'hidden') &&
    option.value !== '' &&
    str(context.previous[field.id]) === option.value
    ? 'normal'
    : status;
}

export function payload(pages: PreviewPage[], context: PreviewRuleContext): SignupDraft {
  const result: SignupDraft = Object.fromEntries(
    pages
      .filter(page => display(page.data, context) === 'normal')
      .map(page => [
        page.key,
        Object.fromEntries(
          page.sections
            .filter(section => display(section.data, context) === 'normal')
            .flatMap(section =>
              section.fields.flatMap(item => {
                const status = display(item.data, context, item.id);
                if (!isInput(item) || flag(item.data['no_submit']) || status === 'hidden' || status === 'disabled')
                  return [];
                const value = context.draft[page.key]?.[item.id] ?? '';
                if (
                  value &&
                  ['radio', 'select'].includes(item.type) &&
                  !item.options.some(o => {
                    if (o.value !== value) return false;
                    const status = optionStatus(o, item, context);
                    return status !== 'disabled' && status !== 'hidden';
                  })
                )
                  return [];
                if (item.type === 'pronouns' && value && pronounValue(toPronounChoice(value)) !== value) return [];
                if (flag(item.data['no_submit_empty']) && (!value || value === '0')) return [];
                return [[item.id, item.type === 'checkbox' ? (checked(value) ? 'on' : 'off') : value]];
              }),
            ),
        ),
      ]),
  );
  for (const page of pages) {
    if (
      result[page.key] &&
      page.sections.some(section => section.module === 'wear' && display(section.data, context) === 'normal')
    ) {
      result[page.key]['wear_orders'] = (context.wearOrders ?? []).map(order => ({
        ...(order.issued ? { id: order.issued.id } : {}),
        wear_id: order.wearId,
        amount: order.amount,
        attributes: order.issued ? [...order.issued.attributeIds] : { ...order.attributes },
      }));
    }
  }
  return result;
}
