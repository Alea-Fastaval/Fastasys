import { describe, expect, it } from 'vitest';
import type { JsonObject } from '@shared/types/signup.types';
import {
  display,
  draftFrom,
  makePage,
  optionStatus,
  payload,
  prefillWearOrders,
  required,
  signupAgeOn,
  translated,
  updateDraft,
} from './signup-preview-form';

const choice = (infosys_id: string, ...excludes: string[]) => ({ infosys_id, type: 'checkbox', excludes });
const entry: JsonObject = {
  sections: [
    { items: [choice('entry:partout', 'entry:1', 'entry:2'), choice('entry:1'), choice('entry:2')] },
    { items: [choice('sleeping:partout', 'sleeping:1'), choice('sleeping:1')] },
    {
      display_logic: [
        { type: 'default', status: 'hidden' },
        { type: 'checkbox', input: 'sleeping:1', status: 'normal' },
      ],
      items: [choice('sleeping_area:regular')],
    },
  ],
};

describe('admission and sleeping choices in the internal signup', () => {
  it.each([
    ['2009-03-24', '2027-03-24', 18],
    ['2009-03-25', '2027-03-24', 17],
    ['2008-02-29', '2027-02-28', 18],
    ['2008-02-29', '2027-03-01', 19],
    ['2009-02-30', '2027-03-24', undefined],
    ['', '2027-03-24', undefined],
    ['2027-03-25', '2027-03-24', undefined],
  ])('uses full calendar years at the convention start for %s / %s', (birth, reference, expected) => {
    expect(signupAgeOn(birth, reference)).toBe(expected);
  });

  it('displays legacy email markup as plain contact text, never raw HTML', () => {
    expect(translated({ da: 'Skriv til [email]spilleder@fastaval.dk[/email]' }, 'da')).toBe(
      'Skriv til spilleder@fastaval.dk',
    );
    expect(translated('<script>alert(1)</script>', 'en')).toBe('<script>alert(1)</script>');
  });

  it('switches between bundles and single days without clearing the other ticket group', () => {
    const pages = [makePage('entry', entry, [], [], {}, [], 'da')];
    let draft = draftFrom(pages);
    const set = (id: string) => {
      draft = updateDraft(pages, draft, 'entry', id, 'on');
    };
    set('entry:partout');
    set('sleeping:partout');
    set('entry:1');
    set('entry:2');
    expect(draft['entry']).toMatchObject({
      'entry:partout': 'off',
      'entry:1': 'on',
      'entry:2': 'on',
      'sleeping:partout': 'on',
    });
    set('sleeping:1');
    set('sleeping_area:regular');
    expect(draft['entry']).toMatchObject({ 'sleeping:partout': 'off', 'sleeping:1': 'on' });
    expect(payload(pages, { draft, previous: {}, config: {}, start: null })['entry']['sleeping_area:regular']).toBe(
      'on',
    );
    set('sleeping:partout');
    expect(draft['entry']).toMatchObject({ 'entry:1': 'on', 'entry:2': 'on', 'sleeping:1': 'off' });
    expect(payload(pages, { draft, previous: {}, config: {}, start: null })['entry']).not.toHaveProperty(
      'sleeping_area:regular',
    );
  });

  it('uses the offered organizer area and game identifiers and includes fields marked required by rules', () => {
    const config = {
      autocomplete: {
        organizer_categories: { '1': { id: 1, da: 'Scenarieforfatter', en: 'Scenario writer' } },
        game_titles: { '71': { id: 71, da: 'Testspil', en: 'Test game' } },
      },
    };
    const organizer: JsonObject = {
      sections: [
        {
          items: [
            {
              infosys_id: 'work_area',
              type: 'text_input',
              required: true,
              autocomplete: { mode: 'exhaustive', list: 'organizer_categories' },
            },
            {
              infosys_id: 'game_id',
              type: 'text_input',
              autocomplete: { mode: 'exhaustive', list: 'game_titles' },
              display_logic: [
                { type: 'default', status: 'hidden' },
                { type: 'field_compare', input: 'work_area', compare: 'equals', value: '1', status: 'required' },
              ],
            },
          ],
        },
      ],
    };
    const page = makePage('organizer', organizer, [], [], {}, [], 'da', config);
    const [area, game] = page.sections[0].fields;
    expect(area.options.map(o => o.value)).toEqual(['1']);
    expect(game.options.map(o => o.value)).toEqual(['71']);
    const context = { draft: { organizer: { work_area: '1', game_id: '71' } }, previous: {}, config, start: null };
    expect(display(game.data, context)).toBe('required');
    expect(required(game, context)).toBe(true);
    expect(payload([page], context)['organizer']).toEqual({ work_area: '1', game_id: '71' });
    expect(
      payload([page], { ...context, draft: { organizer: { work_area: '1', game_id: '72' } } })['organizer'],
    ).toEqual({ work_area: '1' });
  });

  it('renders the stored exhaustive country autocomplete with translated country codes and actual pronouns', () => {
    const pageData: JsonObject = {
      sections: [
        {
          items: [
            {
              infosys_id: 'country',
              type: 'text_input',
              required: true,
              text: { da: 'Land', en: 'Country' },
              autocomplete: { list: 'countries', mode: 'exhaustive', value: 'code' },
            },
          ],
        },
        { module: 'pronouns' },
      ],
    };
    const config = {
      autocomplete: {
        countries: {
          DK: { code: 'DK', da: 'Danmark', en: 'Denmark' },
          DE: { code: 'DE', da: 'Tyskland', en: 'Germany' },
        },
      },
    };
    const page = makePage('practical', pageData, [], [], {}, [], 'da', config);
    const english = makePage('practical', pageData, [], [], {}, [], 'en', config);
    const country = page.sections[0].fields[0];
    const pronouns = page.sections[1].fields[0];
    expect(country.type).toBe('select');
    expect(country.options[0]).toMatchObject({ value: 'DK', text: { da: 'Danmark', en: 'Denmark' } });
    expect(english.sections[0].fields[0].options[0].value).toBe('DK');
    expect(pronouns.type).toBe('pronouns');
    expect(pronouns.options).toEqual([]);
    expect(draftFrom([page])['practical']['pronouns']).toBe('');
    const context = { draft: { practical: { country: 'DK', pronouns: 'nsno' } }, previous: {}, config, start: null };
    expect(payload([page], context)['practical']).toEqual({ country: 'DK', pronouns: 'nsno' });
    for (const value of ['ask', 'ms', 'foms']) {
      expect(
        payload([page], { ...context, draft: { practical: { country: 'DK', pronouns: value } } })['practical'],
      ).toEqual({ country: 'DK', pronouns: value });
    }
    for (const value of ['askns', 'nsns', 'none']) {
      expect(
        payload([page], { ...context, draft: { practical: { country: 'DK', pronouns: value } } })['practical'],
      ).not.toHaveProperty('pronouns');
    }
    expect(
      payload([page], { ...context, draft: { practical: { country: 'Danmark', pronouns: 'nsno' } } })['practical'],
    ).not.toHaveProperty('country');
  });

  it.each(['da', 'en'] as const)('expands configured Fælles ranges in %s without duplicate explicit options', lang => {
    const ids = ['desired_diy_shifts', 'gm_max', 'rules_guide_max'];
    const page = makePage(
      'together',
      {
        disabled_options: { gm_max: ['4'] },
        sections: [
          {
            items: ids.map(id => ({
              infosys_id: id,
              type: 'select',
              options: [
                { value: '0', text: { da: 'Ingen grænse', en: 'No limit' } },
                { value: '2', text: { da: 'To', en: 'Two' } },
              ],
              range: { start: 1, end: 10 },
              display_logic: [{ type: 'default', status: 'normal' }],
            })),
          },
        ],
      },
      [],
      [],
      {},
      [],
      lang,
    );
    const sequence = ['0', '2', '1', '3', '4', '5', '6', '7', '8', '9', '10'];
    for (const field of page.sections[0].fields) {
      expect(field.options.map(option => option.value)).toEqual(sequence);
      expect(field.options[0].text).toEqual({ da: 'Ingen grænse', en: 'No limit' });
      expect(field.options[1].text).toEqual({ da: 'To', en: 'Two' });
    }
    const context = {
      draft: { together: { desired_diy_shifts: '10', gm_max: '4', rules_guide_max: '0' } },
      previous: {},
      config: {},
      start: null,
    };
    expect(payload([page], context)['together']).toEqual({ desired_diy_shifts: '10', rules_guide_max: '0' });
    const invalid = {
      ...context,
      draft: { together: { desired_diy_shifts: '11', gm_max: '3', rules_guide_max: '01' } },
    };
    expect(payload([page], invalid)['together']).toEqual({ gm_max: '3' });
  });

  it('supports positive steps, explicit values, invalid and oversized ranges without affecting radios', () => {
    const page = makePage(
      'together',
      {
        sections: [
          {
            items: [
              { infosys_id: 'step', type: 'select', range: { start: -2, end: 3, step: 2 } },
              { infosys_id: 'invalid', type: 'select', range: { start: 1, end: 10, step: 0 } },
              { infosys_id: 'huge', type: 'select', range: { start: 1, end: 2147483647 } },
              { infosys_id: 'radio', type: 'radio', range: { start: 1, end: 10 } },
            ],
          },
        ],
      },
      [],
      [],
      {},
      [],
      'da',
    );
    expect(page.sections[0].fields.map(field => field.options.map(option => option.value))).toEqual([
      ['-2', '0', '2'],
      [],
      [],
      [],
    ]);
  });

  it('omits unselected activities so admission-only signups remain valid', () => {
    const page = makePage(
      'activity',
      { sections: [{ module: 'activities' }] },
      [
        {
          id: 1,
          type: 'Scenario',
          title: { da: 'Test', en: 'Test' },
          description: { da: '', en: '' },
          canSignUp: true,
          isTimeExclusive: true,
          hasGameMasters: true,
          minAge: null,
          wordPressId: 0,
          playerLanguage: 'DanishAndEnglish',
          gameMasterLanguage: 'DanishAndEnglish',
          maxSignups: 0,
          maxPlayersPerTeam: 4,
        },
      ],
      [
        {
          id: 10,
          activityId: 1,
          day: '2027-03-25',
          startsAt: '2027-03-25T10:00:00Z',
          endsAt: '2027-03-25T14:00:00Z',
          playerSignups: 0,
        },
      ],
      {},
      [],
      'da',
      {},
      { activityConfig: { choices: { prio: { da: ['1', '2', '3', '4'] } } } },
    );
    const context = { draft: draftFrom([page]), previous: {}, config: {}, start: null };
    expect(page.sections[0].fields[0].options.map(option => option.value)).toEqual(['1', '2', '3', '4', '5', '6']);
    expect(page.sections[0].fields[0].options[4].text).toEqual({ da: 'Spilleder', en: 'Game master' });
    expect(payload([page], context)['activity']).toEqual({});
    expect(payload([page], { ...context, draft: { activity: { 'activity:10': '2' } } })['activity']).toEqual({
      'activity:10': '2',
    });
  });

  it('does not offer a closed category to new participants but preserves an existing category', () => {
    const page = makePage(
      'practical',
      {
        disabled_options: { participant: ['Junior'] },
        sections: [
          { items: [{ infosys_id: 'participant', type: 'radio', options: [{ value: 'Junior' }, { value: 'Adult' }] }] },
        ],
      },
      [],
      [],
      {},
      [],
      'da',
    );
    const [field] = page.sections[0].fields;
    const context = { draft: draftFrom([page], { participant: 'Junior' }), previous: {}, config: {}, start: null };
    expect(optionStatus(field.options[0], field, context)).toBe('disabled');
    expect(payload([page], context)['practical']).toEqual({});
    expect(payload([page], { ...context, previous: { participant: 'Junior' } })['practical']).toEqual({
      participant: 'Junior',
    });
  });
});

describe('wear orders in the reviewed signup', () => {
  const item = {
    id: 5,
    name: { da: 'Trøje', en: 'Shirt' },
    description: { da: '', en: '' },
    position: 0,
    prices: [{ participantCategoryId: 1, price: 70 }],
    maxOrder: 3,
    isRequired: false,
    variants: [
      {
        variant: 1,
        kinds: [{ kind: 'Size' as const, attributes: [{ id: 9, name: { da: 'M', en: 'M' }, position: 0 }] }],
      },
    ],
    images: [],
  };
  it('retains the exact issued identity even when no current catalogue matches', () => {
    const loaded = prefillWearOrders(
      [
        {
          id: 701,
          wear_id: 9,
          amount: 2,
          price: 125,
          is_received: true,
          attribute_ids: [98, 99],
          attributes: { size: 99 },
          name: { da: 'Tidligere trøje', en: 'Earlier shirt' },
          attribute_names: [
            { da: 'Gammel', en: 'Old' },
            { da: 'Stor', en: 'Large' },
          ],
        },
      ],
      [],
    );
    expect(loaded.unavailable).toBe(false);
    expect(loaded.orders[0].issued?.id).toBe(701);
    const page = makePage('wear', { sections: [{ module: 'wear' }] }, [], [], {}, [], 'da');
    const context = { draft: {}, previous: {}, config: {}, start: null, wearOrders: loaded.orders };
    expect(payload([page], context)['wear']['wear_orders']).toEqual([
      { id: 701, wear_id: 9, amount: 2, attributes: [98, 99] },
    ]);
    expect(payload([{ ...page, data: { disabled: true } }], context)['wear']).toBeUndefined();
  });
  it('rehydrates exact variants and includes an array only for a visible wear module', () => {
    const prefill = prefillWearOrders([{ wear_id: 5, amount: 2, attributes: { size: 9 } }], [item]);
    expect(prefill.unavailable).toBe(false);
    const page = makePage('wear', { sections: [{ module: 'wear' }] }, [], [], {}, [], 'da');
    const context = { draft: {}, previous: {}, config: {}, start: null, wearOrders: prefill.orders };
    expect(payload([page], context)['wear']['wear_orders']).toEqual([
      { wear_id: 5, amount: 2, attributes: { size: 9 } },
    ]);
    expect(payload([{ ...page, data: { disabled: true } }], context)['wear']).toBeUndefined();
    expect(prefillWearOrders([{ wear_id: 5, amount: 1, attributes: { size: 123 } }], [item]).unavailable).toBe(true);
  });
});
