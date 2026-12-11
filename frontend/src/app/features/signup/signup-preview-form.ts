import type { JsonObject, JsonValue } from '@shared/types/signup.types';
import type { SignupLanguage, SignupActivity, SignupRun } from './participant-signup-api';

export interface PreviewField {
  id: string;
  type: string;
  text: JsonValue;
  data: JsonObject;
  options: { value: string; text: JsonValue; data: JsonObject }[];
  detail?: string;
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
export type PreviewDraft = Record<string, Record<string, string>>;

const inputs = new Set(['text_input', 'text_area', 'checkbox', 'date', 'telephone', 'email', 'radio', 'select']);
const providedModules = new Set(['hero', 'activities', 'pronouns', 'submit']);
const asObject = (value: JsonValue | undefined): JsonObject | undefined =>
  value !== null && typeof value === 'object' && !Array.isArray(value) ? value : undefined;
const list = (value: JsonValue | undefined): JsonObject[] =>
  Array.isArray(value) ? value.map(asObject).filter((x): x is JsonObject => x !== undefined) : [];
const str = (value: JsonValue | undefined) =>
  typeof value === 'boolean' || typeof value === 'number' || typeof value === 'string' ? String(value) : '';
export const flag = (value: JsonValue | undefined) => value === true || value === 'true';
export const checked = (value: string | undefined) => !!value && !['off', '0', 'false'].includes(value);
export const isInput = (field: PreviewField) => !!field.id && inputs.has(field.type);
export const unsupported = (module: string) => !!module && !providedModules.has(module);

export function translated(value: JsonValue | undefined, lang: SignupLanguage): string {
  const values = asObject(value);
  return str(values?.[lang] || values?.[lang === 'da' ? 'en' : 'da'] || value)
    .replace(/\[\/?(?:b|i|u)\]/gi, '')
    .trim();
}

function field(data: JsonObject): PreviewField {
  return {
    id: str(data['infosys_id']),
    type: str(data['type']),
    text: data['text'] ?? null,
    data,
    options: list(data['options']).map(item => ({ value: str(item['value']), text: item['text'] ?? null, data: item })),
  };
}

// A limited preview, not a replacement for the production signup module implementations.
export function makePage(
  key: string,
  data: JsonObject,
  activities: SignupActivity[],
  runs: SignupRun[],
  hero: JsonObject,
  dates: readonly string[],
  lang: SignupLanguage,
): PreviewPage {
  const formatter = new Intl.DateTimeFormat(lang === 'da' ? 'da-DK' : 'en-GB', {
    timeZone: 'Europe/Copenhagen',
    weekday: 'short',
    hour: '2-digit',
    minute: '2-digit',
  });
  const activityById = new Map(activities.filter(item => item.canSignUp).map(x => [x.id, x]));
  return {
    key,
    data,
    sections: list(data['sections']).map(section => {
      const module = str(section['module']);
      const fields = list(section['items']).map(field);
      if (module === 'pronouns') {
        fields.push(
          field({
            infosys_id: 'pronouns',
            type: 'select',
            required: true,
            text: { da: 'Pronomener (begrænset preview)', en: 'Pronouns (limited preview)' },
            options: [{ value: 'ask', text: { da: 'Spørg mig', en: 'Ask me' }, default: true }],
          }),
        );
      } else if (module === 'activities') {
        for (const run of [...runs].sort((a, b) => a.startsAt.localeCompare(b.startsAt) || a.id - b.id)) {
          const activity = activityById.get(run.activityId);
          if (!activity) continue;
          const start = new Date(run.startsAt);
          const end = new Date(run.endsAt);
          fields.push({
            ...field({
              infosys_id: 'activity:' + run.id,
              type: 'select',
              text: { ...activity.title },
              options: [1, 2, 3].map(n => ({ value: String(n), text: { da: n + '. prioritet', en: 'Priority ' + n } })),
            }),
            detail: isNaN(start.valueOf()) || isNaN(end.valueOf()) ? '' : formatter.formatRange(start, end),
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
                detail: day,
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

export interface PreviewRuleContext {
  draft: PreviewDraft;
  previous: JsonObject;
  config: JsonObject;
  start: string | null;
}

function applyRules(
  rules: JsonValue | undefined,
  initial: JsonValue,
  context: PreviewRuleContext,
  ownId?: string,
): JsonValue {
  const valueOf = (id: string) => Object.values(context.draft).find(data => Object.hasOwn(data, id))?.[id];
  const birth = valueOf('birthdate') ?? '';
  const age =
    context.start && birth.length === 10
      ? Number(context.start.slice(0, 4)) -
        Number(birth.slice(0, 4)) -
        (context.start.slice(5) < birth.slice(5) ? 1 : 0)
      : 0;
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
  return flag(data['disabled']) ? 'disabled' : applyRules(data['display_logic'], 'normal', context, ownId);
}

export function required(item: PreviewField, context: PreviewRuleContext): boolean {
  return flag(item.data['required']) || applyRules(item.data['required_if'], false, context, item.id) === true;
}

export function payload(pages: PreviewPage[], context: PreviewRuleContext): PreviewDraft {
  return Object.fromEntries(
    pages
      .filter(page => display(page.data, context) === 'normal')
      .map(page => [
        page.key,
        Object.fromEntries(
          page.sections
            .filter(section => display(section.data, context) === 'normal')
            .flatMap(section =>
              section.fields.flatMap(item => {
                if (!isInput(item) || flag(item.data['no_submit']) || display(item.data, context, item.id) !== 'normal')
                  return [];
                const value = context.draft[page.key]?.[item.id] ?? '';
                if (
                  value &&
                  item.options.length &&
                  !item.options.some(o => o.value === value && display(o.data, context, item.id) === 'normal')
                )
                  return [];
                if (flag(item.data['no_submit_empty']) && (!value || value === '0')) return [];
                return [[item.id, item.type === 'checkbox' ? (checked(value) ? 'on' : 'off') : value]];
              }),
            ),
        ),
      ]),
  );
}
