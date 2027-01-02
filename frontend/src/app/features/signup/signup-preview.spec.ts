import { Location } from '@angular/common';
import { selectLabel } from '@shared/components/select/select.testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SignupPreviewComponent } from './signup-preview';
import { canOpenSignupPreview } from './signup-preview-access';
import { signupQuoteDebounceMs } from './participant-signup-session';
import { signupPreviewRoutes } from './signup-preview.routes';

const status = {
  isSignupOpen: true,
  isJuniorSignupOpen: false,
  isLateSignup: false,
  signupEnd: '2027-02-28',
  conventionStart: '2027-03-24',
  conventionEnd: '2027-03-25',
};
const labels = (da: string, en: string) => ({ da, en });
const result = {
  errors: {},
  categories: {
    entry: [{ key: 'entry:partout', price: 400 }],
    activity: [{ key: 'activity:10', price: 30 }],
    practical: [{ key: 'fornavn', price: 0 }],
  },
  total: 430,
  paid: 0,
};

describe('internal participant signup preview', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<SignupPreviewComponent>;
  let host: HTMLElement;
  let routeData: { staffPreview?: boolean; publicSignup?: boolean };
  let routeFragment: string | null;

  beforeEach(() => {
    routeData = {};
    routeFragment = null;
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              data: routeData,
              get fragment() {
                return routeFragment;
              },
            },
          },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const sleepingTick = (id: string, text: string, extra = {}) => ({
    infosys_id: id,
    type: 'checkbox',
    text: labels(text, text),
    ...extra,
  });
  const lodgingSections = [
    {
      headline: labels('Nætter', 'Nights'),
      items: [
        sleepingTick('sleeping:partout', 'Alle nætter', { excludes: ['sleeping:1', 'sleeping:2'] }),
        sleepingTick('sleeping:1', 'Onsdag'),
        sleepingTick('sleeping:2', 'Torsdag'),
      ],
    },
    {
      headline: labels('Sovesale', 'Dormitories'),
      display_logic: [
        { type: 'default', status: 'hidden' },
        ...['sleeping:partout', 'sleeping:1', 'sleeping:2'].map(input => ({
          type: 'checkbox',
          input,
          status: 'normal',
        })),
      ],
      items: [
        sleepingTick('sleeping_area:regular', 'Almindelig sovesal'),
        sleepingTick('sleeping_area:sober', 'Stille- og ædrusovesal'),
        sleepingTick('sleeping_area:organizer', 'Arrangørsovesal'),
        sleepingTick('sleeping_area:family', 'FastaFamily', {
          display_logic: [
            { type: 'default', status: 'disabled' },
            { type: 'checkbox', status: 'normal', input: 'sleeping:partout' },
          ],
        }),
        { infosys_id: 'note:sleeping', type: 'text_area', text: labels('Bemærkning', 'Note') },
      ],
    },
  ];

  function init(
    isSignupOpen = true,
    includeDigits = false,
    conditional = false,
    lodging = false,
    moduleFixtures = false,
    multiDay = false,
    fourPriorities = false,
    late = false,
    togetherRanges = false,
    ageRestricted = false,
    groupedJunior = false,
    maximumAgeRestricted = false,
    fullAutomatic = false,
  ): void {
    fixture = TestBed.createComponent(SignupPreviewComponent);
    host = fixture.nativeElement as HTMLElement;
    if (routeData.publicSignup)
      http.match(request => request.url.startsWith('/assets/i18n/')).forEach(request => request.flush({}));
    http
      .expectOne('/api/signup/pages')
      .flush([
        { key: 'activity', order: 20 },
        { key: 'practical', order: 10 },
        { key: 'entry', order: 15 },
        { key: 'together', order: 30 },
        ...(moduleFixtures ? [{ key: 'food', order: 25 }] : []),
        ...(conditional ? [{ key: 'junior', order: 12 }] : []),
      ]);
    http.expectOne('/api/signup/pages/practical').flush({
      title: labels('Dine oplysninger', 'Your details'),
      sections: [
        {
          items: [
            {
              infosys_id: 'participant',
              type: 'radio',
              text: labels('Deltagertype', 'Participant type'),
              options: [
                { value: 'Deltager', text: labels('Deltager', 'Participant'), default: true },
                ...(lodging ? [{ value: 'Arrangør', text: labels('Arrangør', 'Organizer') }] : []),
                ...(conditional ? [{ value: 'Juniordeltager', text: labels('Juniordeltager', 'Junior') }] : []),
              ],
            },
            { infosys_id: 'fornavn', type: 'text_input', required: true, text: labels('Fornavn', 'First name') },
            { infosys_id: 'birthdate', type: 'date', text: labels('Fødselsdato', 'Birth date') },
            { infosys_id: 'email', type: 'email', text: labels('E-mail', 'Email') },
            { infosys_id: 'gdpr_accept', type: 'checkbox', required: true, text: labels('Samtykke', 'Consent') },
            ...(includeDigits
              ? [
                  {
                    infosys_id: 'numeric_ref',
                    type: 'text_input',
                    digits_only: true,
                    text: labels('Reference', 'Reference'),
                  },
                ]
              : []),
          ],
        },
        { module: 'pronouns' },
      ],
    });
    if (conditional) {
      http.expectOne('/api/signup/pages/junior').flush({
        title: labels('Junior', 'Junior'),
        display_logic: [
          { type: 'default', status: 'disabled' },
          { type: 'field_compare', status: 'normal', input: 'participant', compare: 'equals', value: 'Juniordeltager' },
        ],
        sections: [
          {
            items: [
              { infosys_id: 'junior:contact_name', type: 'text_input', text: labels('Kontaktperson', 'Contact') },
              ...(moduleFixtures
                ? [{ infosys_id: 'junior:plus', type: 'checkbox', text: labels('Junior Plus', 'Junior Plus') }]
                : []),
            ],
          },
        ],
      });
    }
    http.expectOne('/api/signup/pages/entry').flush({
      title: labels('Indgang', 'Entry'),
      sections: [
        { items: [{ infosys_id: 'entry:partout', type: 'checkbox', text: labels('Partout', 'All days') }] },
        ...(lodging ? lodgingSections : []),
      ],
    });
    http.expectOne('/api/signup/pages/activity').flush({
      title: labels('Aktiviteter', 'Activities'),
      sections: [
        { items: [{ infosys_id: 'activity_language:dansk', type: 'checkbox', text: labels('Dansk', 'Danish') }] },
        { module: 'activities' },
      ],
    });
    http.expectOne('/api/signup/pages/together').flush({
      title: labels('Helte', 'Heroes'),
      sections: [
        { module: 'hero' },
        ...(togetherRanges
          ? [
              {
                items: ['desired_diy_shifts', 'gm_max', 'rules_guide_max'].map(id => ({
                  infosys_id: id,
                  type: 'select',
                  text: labels(id, id),
                  options: [{ value: '0', text: labels('Ingen grænse', 'No limit') }],
                  range: { start: 1, end: 10 },
                })),
              },
            ]
          : []),
      ],
    });
    if (moduleFixtures) {
      http.expectOne('/api/signup/pages/food').flush({ title: labels('Mad', 'Food'), sections: [{ module: 'food' }] });
      http.expectOne('/api/signup/food').flush([
        {
          id: 8,
          date: '2027-03-25',
          mealPeriod: 'Dinner',
          startsAt: '2027-03-25T17:00:00Z',
          endsAt: '2027-03-25T18:00:00Z',
          foodTypes: [
            { id: 101, name: labels('Standardmad', 'Standard meal'), price: 40, diet: 'Standard' },
            { id: 102, name: labels('Vegetarmad', 'Vegetarian meal'), price: 40, diet: 'Vegetarian' },
          ],
        },
      ]);
    }
    http.expectOne('/api/signup/config/activities').flush({
      day_cutoff: '4',
      choices: {
        prio: {
          da: fourPriorities ? ['1', '2', '3', '4'] : ['1', '2', '3'],
          en: fourPriorities ? ['1', '2', '3', '4'] : ['1', '2', '3'],
        },
      },
    });
    http.expectOne('/api/signup/status').flush({
      ...status,
      isSignupOpen,
      isLateSignup: late,
      ...(routeData.publicSignup ? { publicSignupReleased: true } : {}),
      ...((conditional && moduleFixtures) || multiDay ? { conventionEnd: '2027-03-28' } : {}),
    });
    http.expectOne('/api/signup/config/main').flush(lodging ? { age_kid: 15 } : {});
    http
      .expectOne('/api/signup/config/hero')
      .flush({ min_select: 3, times: [{ infosys_id: 'morning', text: labels('Morgen', 'Morning'), skip: 1 }] });
    http.expectOne('/api/signup/activities').flush({
      activities: [
        {
          id: 1,
          type: 'Scenario',
          title: labels('Scenarie', 'Scenario'),
          canSignUp: true,
          hasGameMasters: true,
          ...(maximumAgeRestricted ? { maxAge: 11 } : ageRestricted ? { minAge: 18 } : {}),
          ...(fourPriorities ? { gameMasterLanguage: 'Danish' } : {}),
        },
        ...(conditional && moduleFixtures
          ? [
              {
                id: 5,
                type: 'Junior',
                title: labels('Junior-test', 'Junior test'),
                description: labels('Kun ved åbning', 'Only on opening'),
                contentWarnings: labels('Høj lyd', 'Loud sound'),
                canSignUp: true,
                hasGameMasters: true,
                maxSignups: 10,
              },
            ]
          : []),
        ...(groupedJunior && ageRestricted
          ? [
              {
                id: 6,
                type: 'Junior',
                title: labels('Junior fra 13 år', 'Junior aged 13 and up'),
                canSignUp: true,
                hasGameMasters: false,
                ...(maximumAgeRestricted ? { minAge: 10, maxAge: 11 } : { minAge: 13 }),
              },
            ]
          : []),
        ...(moduleFixtures
          ? [
              {
                id: 2,
                type: 'BoardGame',
                title: labels('Brætspiltest', 'Board game test'),
                canSignUp: true,
                hasGameMasters: true,
                maxSignups: 1,
                maxPlayersPerTeam: 4,
              },
              {
                id: 3,
                type: 'Quest',
                title: labels('Questtest', 'Quest test'),
                canSignUp: true,
                hasGameMasters: false,
              },
              {
                id: 4,
                type: 'Quest',
                title: labels('Lukket test', 'Closed test'),
                canSignUp: false,
                hasGameMasters: false,
              },
            ]
          : []),
      ],
      runs: [
        ...(groupedJunior
          ? [
              {
                id: 20,
                activityId: 3,
                day: '2027-03-27',
                startsAt: '2027-03-27T12:00:00Z',
                endsAt: '2027-03-27T13:00:00Z',
              },
            ]
          : []),
        ...(groupedJunior && ageRestricted
          ? [
              {
                id: 19,
                activityId: 3,
                day: '2027-03-27',
                startsAt: '2027-03-27T18:00:00Z',
                endsAt: '2027-03-27T20:00:00Z',
              },
            ]
          : []),
        ...(multiDay
          ? [
              {
                id: 18,
                activityId: 1,
                day: '2027-03-27',
                startsAt: '2027-03-27T12:00:00Z',
                endsAt: '2027-03-27T14:00:00Z',
              },
            ]
          : []),
        ...(conditional && moduleFixtures
          ? [
              {
                id: 15,
                activityId: 5,
                day: '2027-03-27',
                startsAt: '2027-03-27T10:00:00Z',
                endsAt: '2027-03-27T12:00:00Z',
              },
              {
                id: 16,
                activityId: 1,
                day: '2027-03-27',
                startsAt: '2027-03-27T11:00:00Z',
                endsAt: '2027-03-27T14:00:00Z',
              },
              {
                id: 17,
                activityId: 3,
                day: '2027-03-27',
                startsAt: '2027-03-27T22:00:00Z',
                endsAt: '2027-03-28T00:00:00Z',
              },
            ]
          : []),
        {
          id: 10,
          activityId: 1,
          day: '2027-03-25',
          startsAt: '2027-03-25T10:00:00Z',
          endsAt: '2027-03-25T14:00:00Z',
          ...(moduleFixtures
            ? { additionalBlocks: [{ startsAt: '2027-03-25T17:00:00Z', endsAt: '2027-03-25T18:00:00Z' }] }
            : {}),
        },
        ...(moduleFixtures
          ? [
              {
                id: 11,
                activityId: 1,
                day: '2027-03-24',
                startsAt: '2027-03-24T10:00:00Z',
                endsAt: '2027-03-24T14:00:00Z',
              },
              {
                id: 12,
                activityId: 2,
                day: '2027-03-25',
                startsAt: '2027-03-25T15:00:00Z',
                endsAt: '2027-03-25T18:00:00Z',
                playerSignups: 1,
              },
              {
                id: 13,
                activityId: 3,
                day: '2027-03-26',
                startsAt: '2027-03-26T15:00:00Z',
                endsAt: '2027-03-26T17:00:00Z',
                playerSignups: 0,
                ...(multiDay
                  ? {
                      additionalBlocks: [
                        { startsAt: '2027-03-27T00:00:00Z', endsAt: '2027-03-27T01:00:00Z' },
                        { startsAt: '2027-03-27T11:00:00Z', endsAt: '2027-03-27T13:00:00Z' },
                      ],
                    }
                  : {}),
              },
              {
                id: 14,
                activityId: 4,
                day: '2027-03-26',
                startsAt: '2027-03-26T15:00:00Z',
                endsAt: '2027-03-26T17:00:00Z',
                playerSignups: 0,
              },
            ]
          : []),
      ].filter(run => !groupedJunior || run.id !== 15),
      juniorGroups: groupedJunior
        ? [
            {
              id: 101,
              activityId: 5,
              day: '2027-03-27',
              playerSignups: fullAutomatic ? 13 : 0,
              maxPlayerWishes: 12,
              capacityDerived: true,
              candidateWindows: [
                { startsAt: '2027-03-27T10:00:00Z', endsAt: '2027-03-27T12:00:00Z' },
                { startsAt: '2027-03-27T13:00:00Z', endsAt: '2027-03-27T15:00:00Z' },
              ],
            },
            ...(ageRestricted
              ? [
                  {
                    id: 102,
                    activityId: 6,
                    day: '2027-03-27',
                    playerSignups: 0,
                    maxPlayerWishes: 10,
                    candidateWindows: [{ startsAt: '2027-03-27T18:00:00Z', endsAt: '2027-03-27T20:00:00Z' }],
                  },
                ]
              : []),
          ]
        : [],
    });
    fixture.detectChanges();
  }

  function query<T extends HTMLElement>(selector: string): T {
    const node = host.querySelector<T>(selector);
    if (!node) throw new Error('Missing test control: ' + selector);
    return node;
  }

  function fill(selector: string, value: string): void {
    if (selector === '#preview-language') {
      selectLabel(fixture, query(selector).closest('app-select'), value === 'en' ? 'English' : 'Dansk');
      return;
    }
    const node = query<HTMLInputElement | HTMLSelectElement>(selector);
    node.value = value;
    node.dispatchEvent(new Event(node instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
    fixture.detectChanges();
  }

  function click(selector: string): void {
    query<HTMLElement>(selector).click();
    fixture.detectChanges();
  }

  function next(): void {
    click('.step-actions .primary');
  }

  function goTo(index: number): void {
    const targets = host.querySelectorAll<HTMLButtonElement>('.step-rail .step-link');
    targets[index].click();
    fixture.detectChanges();
  }

  function prepareReview(priority = '1'): void {
    fill('#preview-practical-0-1', 'Test');
    fill('#preview-practical-0-2', '1990-05-01');
    fill('#preview-practical-0-3', 'test@example.invalid');
    click('#preview-practical-0-4');
    fill('#preview-practical-1-0', 'ask');
    next();
    click('#preview-entry-0-0');
    next();
    click('#preview-activity-0-0');
    click('#preview-activity-1-0-choice-0');
    click('#preview-activity-1-0-wish-' + priority);
    next();
    click('#preview-together-0-0');
    const form = query<HTMLFormElement>('form:has(button.primary)');
    const invalid = [
      ...form.querySelectorAll<HTMLInputElement | HTMLSelectElement>('input:invalid, select:invalid'),
    ].map(node => node.id || node.name);
    expect(invalid).toEqual([]);
    click('button.primary[type=submit]');
  }

  it('retains occurrence choices across day filters and submits an explicit meal selection', () => {
    init(true, false, false, false, true);
    goTo(2);
    click('[data-activity-day="2027-03-25"]');
    // Sorting is independent of filtering; the second occurrence keeps one field for BOTH time blocks.
    expect(host.querySelector('#preview-activity-1-0')).toBeNull();
    expect(host.querySelector('#preview-activity-1-1')).toBeNull();
    expect(query('#preview-activity-1-1-toggle').textContent).toContain('·');
    expect(query('[data-activity-id="activity:10"]').querySelectorAll('.activity-bar')).toHaveLength(2);
    expect(query('#preview-activity-1-1-toggle').textContent).toContain('Samtidige aktiviteter');
    expect(query('.activity-ruler').textContent).toContain('11');
    click('#preview-activity-1-1-choice-0');
    expect(query('#preview-activity-1-1-wish-4').getAttribute('aria-label')).toContain('Spilleder');
    click('#preview-activity-1-1-wish-4');
    click('[data-activity-day="2027-03-24"]');
    expect(host.querySelector('#preview-activity-1-1')).toBeNull();
    click('[data-activity-day=""]');
    expect(query('#preview-activity-1-1-choice-0').textContent).toContain('SL');
    const types = '#preview-activity-type-1';
    expect([...query<HTMLSelectElement>(types).options].map(option => option.value)).toEqual([
      '',
      'Scenario',
      'BoardGame',
      'Quest',
    ]);
    fill(types, 'BoardGame');
    expect(host.querySelector('#preview-activity-1-1')).toBeNull();
    click('#preview-activity-1-2-choice-0');
    expect(
      [...host.querySelectorAll<HTMLButtonElement>('#preview-activity-1-2-choices button')]
        .filter(option => !option.disabled)
        .map(option => option.dataset['wish']),
    ).toEqual(['4', '']);
    fill(types, 'Quest');
    expect(host.textContent).toContain('Questtest');
    expect(host.textContent).not.toContain('Lukket test');
    click('[data-activity-day="2027-03-24"]');
    expect(host.textContent).toContain('Ingen aktiviteter matcher dit valg');
    click('[data-activity-day=""]');
    fill(types, '');
    expect(query('#preview-activity-1-1-choice-0').textContent).toContain('SL');

    goTo(3);
    const food = query<HTMLSelectElement>('#preview-food-0-0');
    expect(food.value).toBe('');
    expect([...food.options].map(option => option.textContent?.trim())).toContain('Vegetarmad');
    fill('#preview-food-0-0', '102');
    goTo(0);
    fill('#preview-practical-0-1', 'Test');
    fill('#preview-practical-0-2', '1990-05-01');
    fill('#preview-practical-0-3', 'test@example.invalid');
    click('#preview-practical-0-4');
    fill('#preview-practical-1-0', 'ask');
    goTo(1);
    click('#preview-entry-0-0');
    goTo(4);
    click('button.primary[type=submit]');
    const submit = http.expectOne('/api/signup/submit');
    expect(submit.request.body.signup.food).toEqual({ 'food:8': '102' });
    expect(submit.request.body.signup.activity).toEqual(expect.objectContaining({ 'activity:10': '4' }));
    submit.flush({
      token: null,
      result: { ...result, errors: { activity: [{ type: 'exclusive_overlap', id: 'activity:10' }] } },
    });
    fixture.detectChanges();
    expect(query('.messages').textContent).toContain('overlapper');
    click('.messages .error-link');
    expect(query('#preview-activity-1-1-choice-0').getAttribute('aria-expanded')).toBe('true');
    expect(query('#preview-activity-1-1-wish-4').getAttribute('aria-pressed')).toBe('true');
    expect(query('#preview-activity-1-1-choice-0').textContent).toContain('SL');
  });

  it('opens title details separately from the semantic color bar and uses the configured four priorities and GM rules', () => {
    init(true, false, false, false, true, false, true);
    goTo(2);
    click('[data-activity-day="2027-03-25"]');
    const row = '[data-activity-id="activity:10"]';
    expect(query(row).getAttribute('data-activity-type')).toBe('Scenario');
    expect(query('.activity-legend').textContent).toContain('Rollespil');
    expect(query('.activity-legend').textContent).toContain('Brætspil');
    expect(query('.activity-legend').textContent).toContain('FastaQuests');
    click(row + ' .activity-card-toggle');
    expect(query(row + ' .activity-detail').textContent).toContain('Rollespil');
    expect(host.querySelector('.activity-choice-panel')).toBeNull();
    click(row + ' .activity-bar');
    expect(host.querySelector('.activity-detail')).toBeNull();
    expect(
      [...host.querySelectorAll<HTMLButtonElement>('.activity-choice-buttons button')]
        .filter(o => !o.disabled)
        .map(o => o.dataset['wish']),
    ).toEqual(['1', '2', '3', '4', '']);
    expect(query(row + ' [data-wish="5"]').textContent).toContain('SL');
    click(row + ' [data-wish="4"]');
    expect(query(row + ' .activity-bar-choice').textContent).toContain('4. prio');
    const shortBar = query(row + ' .activity-bar:nth-child(2)');
    expect(shortBar.querySelector('.activity-bar-compact')?.textContent?.trim()).toBe('4');
    expect(shortBar.getAttribute('aria-label')).toContain('4');
    expect(shortBar.getAttribute('title')).toContain('4');
    expect(host.querySelector('.activity-choice-panel')).toBeNull();
    click('#preview-activity-0-0');
    click(row + ' .activity-bar');
    expect(query(row + ' [data-wish="5"]').getAttribute('aria-label')).toContain('Spilleder');
    expect(query<HTMLButtonElement>(row + ' [data-wish="5"]').disabled).toBe(false);
    expect(query<HTMLButtonElement>(row + ' [data-wish="6"]').disabled).toBe(false);
    click(row + ' [data-wish="6"]');
    expect(query(row + ' .activity-bar-choice').textContent).toContain('SL + 1');
    expect(query(row + ' .activity-bar:nth-child(2) .activity-bar-compact').textContent?.trim()).toBe('✓');
    click(row + ' .activity-bar');
    click(row + ' [data-wish=""]');
    expect(query(row + ' .activity-bar-choice').textContent).toContain('+');
  });

  it('projects a Friday occurrence with late-night and Saturday continuations without duplicate wishes', () => {
    init(true, false, false, false, true, true);
    goTo(2);
    const friday = '[data-activity-date="2027-03-26"] [data-activity-id="activity:13"]';
    const saturday = '[data-activity-date="2027-03-27"] [data-activity-id="activity:13"]';
    click('[data-activity-day="2027-03-26"]');
    expect(query(friday).querySelectorAll('.activity-bar')).toHaveLength(2);
    click(friday + ' .activity-bar');
    const fridayBar = query<HTMLButtonElement>(friday + ' .activity-bar');
    click(friday + ' [data-wish="2"]');
    click('[data-activity-day="2027-03-27"]');
    expect(query(saturday).querySelectorAll('.activity-bar')).toHaveLength(1);
    expect(query(saturday).textContent).toContain('Fortsættelse');
    expect(query(saturday).textContent).toContain('2. prio');
    expect(query(saturday).textContent).toContain('Samtidige aktiviteter');
    expect(query('[data-activity-id="activity:18"]').textContent).toContain('Samtidige aktiviteter');
    click(saturday + ' .activity-bar');
    const saturdayBar = query<HTMLButtonElement>(saturday + ' .activity-bar');
    expect(query(saturday + ' [data-wish="2"]').getAttribute('aria-pressed')).toBe('true');
    expect(saturdayBar.id).not.toBe(fridayBar.id);
    click(saturday + ' [data-wish="1"]');
    click('[data-activity-day=""]');
    expect(query(friday).textContent).toContain('1. prio');
    expect(query(saturday).textContent).toContain('1. prio');
    click(saturday + ' .activity-bar');
    expect(host.querySelectorAll('.activity-choice-panel')).toHaveLength(1);
    click(saturday + ' [data-wish="2"]');
    goTo(0);
    fill('#preview-practical-0-1', 'Synthetic');
    fill('#preview-practical-0-2', '1986-04-24');
    fill('#preview-practical-0-3', 'test@example.invalid');
    click('#preview-practical-0-4');
    fill('#preview-practical-1-0', 'ask');
    goTo(1);
    click('#preview-entry-0-0');
    goTo(4);
    click('button.primary[type=submit]');
    const submit = http.expectOne('/api/signup/submit');
    expect(submit.request.body.signup.activity).toEqual({ 'activity_language:dansk': 'off', 'activity:13': '2' });
    submit.flush({
      token: null,
      result: { ...result, errors: { activity: [{ type: 'exclusive_overlap', id: 'activity:13' }] } },
    });
    fixture.detectChanges();
    expect(query('.messages').textContent).toContain('samme prioritet');
    expect(query('.messages').textContent).not.toContain('førsteprioritet');
  });

  it('keeps a reusable bookmark inert until explicit activation and opens with an in-memory session', () => {
    routeData.publicSignup = true;
    routeFragment = 'access=' + 'A'.repeat(64);
    init();
    http.expectNone('/api/signup/access/redeem');
    click('#signup-bookmark-open');
    const redeem = http.expectOne('/api/signup/access/redeem');
    expect(redeem.request.method).toBe('POST');
    expect(redeem.request.body).toEqual({ token: 'A'.repeat(64) });
    redeem.flush({ accessSession: 'synthetic-session' });
    const load = http.expectOne('/api/signup/load');
    expect(load.request.body).toEqual({ accessSession: 'synthetic-session' });
    load.flush({ id: 99, signup: {}, warnings: [], errors: [] });
    TestBed.tick();
    fixture.detectChanges();
    expect(query('#signup-loaded-status').textContent).toContain('99');
    expect(host.querySelector('#signup-bookmark-title')).toBeNull();
  });

  it('retains the participant draft when the short-lived bookmark session expires during review', () => {
    routeData.publicSignup = true;
    routeFragment = 'access=' + 'A'.repeat(64);
    init();
    click('#signup-bookmark-open');
    http.expectOne('/api/signup/access/redeem').flush({ accessSession: 'synthetic-session' });
    http.expectOne('/api/signup/load').flush({ id: 99, signup: {}, warnings: [], errors: [] });
    TestBed.tick();
    fixture.detectChanges();
    prepareReview();
    http
      .expectOne('/api/signup/submit')
      .flush(
        { token: null, result: { ...result, errors: { confirm: [{ type: 'wrong_info' }] } } },
        { status: 400, statusText: 'Bad Request' },
      );
    TestBed.tick();
    fixture.detectChanges();
    goTo(0);
    expect(query<HTMLInputElement>('#preview-practical-0-1').value).toBe('Test');
    http.expectNone('/api/signup/confirm');
    expect(host.querySelector('#signup-loaded-status')).not.toBeNull();
    click('#signup-bookmark-refresh');
    http.expectOne('/api/signup/access/redeem').flush({ accessSession: 'renewed-session' });
    http.expectOne('/api/signup/load').flush({ id: 99, signup: { fornavn: 'Server value' }, warnings: [], errors: [] });
    TestBed.tick();
    fixture.detectChanges();
    expect(query<HTMLInputElement>('#preview-practical-0-1').value).toBe('Test');
    expect(host.textContent).toMatch(/Dine ændringer er bevaret\.|Your changes are retained\./);
  });

  it('sets the same relative personal bookmark only after successful manual retrieval', () => {
    routeData.publicSignup = true;
    init();
    const location = vi.spyOn(TestBed.inject(Location), 'replaceState');
    click('#signup-retrieval-toggle');
    fill('#preview-id', '99');
    fill('#preview-code', '123456');
    click('.load button');
    const link = '/signup#access=' + 'B'.repeat(64);
    http.expectOne('/api/signup/load').flush({ id: 99, signup: {}, warnings: [], errors: [], registrationLink: link });
    TestBed.tick();
    fixture.detectChanges();
    expect(location).toHaveBeenLastCalledWith(link);
    location.mockRestore();
  });

  it.each(['da', 'en'] as const)('keeps the existing signup lookup collapsed and recoverable (%s)', lang => {
    routeData.publicSignup = true;
    init();
    fill('#preview-language', lang);
    http.match(request => request.url.startsWith('/assets/i18n/')).forEach(request => request.flush({}));
    const toggle = query<HTMLButtonElement>('#signup-retrieval-toggle');
    const panel = query<HTMLElement>('#signup-retrieval-panel');
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(panel.hidden).toBe(true);
    click('#signup-retrieval-toggle');
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(panel.hidden).toBe(false);
    expect(query<HTMLAnchorElement>('#signup-retrieval-panel a').getAttribute('href')).toBe('/signup/recovery');
    fill('#preview-id', '99');
    fill('#preview-code', '123456');
    click('.load button');
    http.expectOne('/api/signup/load').flush({ id: null, signup: {}, warnings: [], errors: [] });
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    expect(panel.hidden).toBe(false);
    expect(query('#signup-retrieval-error').textContent).toContain(
      lang === 'da' ? 'Ingen tilmelding' : 'No existing signup',
    );
    fill('#preview-id', '99');
    fill('#preview-code', '987654');
    click('.load button');
    http.expectOne('/api/signup/load').flush({ id: 99, signup: {}, warnings: [], errors: [] });
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    expect(panel.hidden).toBe(true);
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(query('#signup-loaded-status').textContent).toContain('99');
  });

  it.each(['rejected', 'network'] as const)(
    'requires explicit draft replacement and restores a new draft after %s lookup',
    failure => {
      routeData.publicSignup = true;
      init();
      fill('#preview-practical-0-1', 'My unfinished signup');
      click('#signup-retrieval-toggle');
      fill('#preview-id', '99');
      fill('#preview-code', '123456');
      expect(query<HTMLButtonElement>('.load button').disabled).toBe(true);
      click('#signup-retrieval-panel input[type="checkbox"]');
      expect(query<HTMLButtonElement>('.load button').disabled).toBe(false);
      click('.load button');
      const request = http.expectOne('/api/signup/load');
      if (failure === 'network') request.error(new ProgressEvent('error'));
      else request.flush({ id: null, signup: {}, warnings: [], errors: [] });
      TestBed.tick();
      fixture.detectChanges();
      click('button[data-continue-signup-draft]');
      expect(query<HTMLInputElement>('#preview-practical-0-1').value).toBe('My unfinished signup');
      expect(query<HTMLElement>('#signup-retrieval-panel').hidden).toBe(true);
    },
  );

  it('clears authenticated participant A when a different participant lookup is rejected', () => {
    routeData.publicSignup = true;
    init();
    click('#signup-retrieval-toggle');
    fill('#preview-id', '99');
    fill('#preview-code', '123456');
    click('.load button');
    http
      .expectOne('/api/signup/load')
      .flush({ id: 99, signup: { fornavn: 'Synthetic participant A' }, warnings: [], errors: [] });
    TestBed.tick();
    fixture.detectChanges();
    expect(query('#signup-loaded-status').textContent).toContain('99');
    expect(query<HTMLInputElement>('#preview-practical-0-1').value).toBe('Synthetic participant A');
    click('#signup-retrieval-toggle');
    fill('#preview-id', '100');
    fill('#preview-code', '654321');
    click('.load button');
    http.expectOne('/api/signup/load').flush({ id: null, signup: {}, warnings: [], errors: [] });
    TestBed.tick();
    fixture.detectChanges();
    expect(host.querySelector('#signup-loaded-status')).toBeNull();
    expect(host.querySelector('[data-continue-signup-draft]')).toBeNull();
    expect(host.textContent).not.toContain('Synthetic participant A');
    const reset = [...host.querySelectorAll<HTMLButtonElement>('button')].find(button =>
      /Start ny kladde|Start new draft/.test(button.textContent ?? ''),
    );
    if (!reset) throw new Error('Missing start new draft control');
    reset.click();
    fixture.detectChanges();
    expect(query<HTMLInputElement>('#preview-practical-0-1').value).not.toBe('Synthetic participant A');
  });

  it.each(['da', 'en'] as const)('shows every block once in the actual public review (%s)', lang => {
    routeData.publicSignup = true;
    init(true, false, false, false, true, true);
    expect(host.querySelector('.preview.public-signup')).not.toBeNull();
    fill('#preview-language', lang);
    http.match(request => request.url.startsWith('/assets/i18n/')).forEach(request => request.flush({}));
    fill('#preview-practical-0-1', 'Synthetic');
    fill('#preview-practical-0-2', '1986-04-24');
    fill('#preview-practical-0-3', 'test@example.invalid');
    click('#preview-practical-0-4');
    fill('#preview-practical-1-0', 'ask');
    goTo(1);
    click('#preview-entry-0-0');
    goTo(2);
    click('[data-activity-day="2027-03-26"]');
    click('[data-activity-id="activity:13"] .activity-bar');
    click('[data-activity-id="activity:13"] [data-wish="2"]');
    click('[data-activity-day="2027-03-27"]');
    expect(query('[data-activity-id="activity:13"]').textContent).toContain(lang === 'da' ? '2. prio' : 'P2');
    click('[data-activity-day="2027-03-24"]');
    click('[data-activity-id="activity:11"] .activity-bar');
    click('[data-activity-id="activity:11"] [data-wish="1"]');
    goTo(4);
    click('button.primary[type=submit]');
    const request = http.expectOne('/api/signup/submit');
    expect(request.request.body.signup.activity).toEqual({
      'activity_language:dansk': 'off',
      'activity:11': '1',
      'activity:13': '2',
    });
    request.flush({ token: 'synthetic-review-only', result });
    fixture.detectChanges();
    const format = new Intl.DateTimeFormat(lang === 'da' ? 'da-DK' : 'en-GB', {
      weekday: 'short',
      day: 'numeric',
      month: 'short',
      hour: '2-digit',
      minute: '2-digit',
      timeZone: 'Europe/Copenhagen',
    });
    const rows = [...host.querySelectorAll('.review-answers dt')].map(row => row.textContent ?? '');
    const quest = rows.filter(row => row.includes(lang === 'da' ? 'Questtest' : 'Quest test'));
    expect(quest).toHaveLength(1);
    for (const [start, end] of [
      ['2027-03-26T15:00:00Z', '2027-03-26T17:00:00Z'],
      ['2027-03-27T00:00:00Z', '2027-03-27T01:00:00Z'],
      ['2027-03-27T11:00:00Z', '2027-03-27T13:00:00Z'],
    ])
      expect(quest[0]).toContain(format.formatRange(new Date(start), new Date(end)));
    const single = rows.filter(row => row.includes(lang === 'da' ? 'Scenarie' : 'Scenario'));
    expect(single).toHaveLength(1);
    expect(single[0]).toContain(format.formatRange(new Date('2027-03-24T10:00:00Z'), new Date('2027-03-24T14:00:00Z')));
    http.expectNone('/api/signup/confirm');
  });

  it.each(['da', 'en'] as const)('hides age-restricted occurrences in the Junior Plus calendar (%s)', lang => {
    init(true, false, true, true, true, false, false, false, false, true);
    fill('#preview-language', lang);
    fill('#preview-practical-0-2', '2014-11-09');
    click('input[value="Juniordeltager"]');
    goTo(3);
    expect(host.querySelector('[data-activity-id="activity:11"]')).toBeNull();
    goTo(1);
    click('#preview-junior-0-1');
    goTo(3);
    click('[data-activity-day=""]');
    expect(host.querySelector('[data-activity-id="activity:11"]')).toBeNull();
    expect(host.querySelector('[data-activity-id="activity:12"]')).not.toBeNull();
    expect(host.querySelector('[data-activity-id="activity:13"]')).not.toBeNull();
    click('[data-activity-day="2027-03-27"]');
    const junior = '[data-activity-id="activity:15"]';
    expect(query<HTMLButtonElement>(junior + ' .activity-bar').disabled).toBe(false);
    click(junior + ' .activity-bar');
    expect(query<HTMLButtonElement>(junior + ' [data-wish="1"]').disabled).toBe(false);
    expect(query<HTMLButtonElement>(junior + ' [data-wish="4"]').disabled).toBe(true); // existing under-age GM gate
    goTo(0);
    click('input[value="Deltager"]');
    fill('#preview-practical-0-2', '1986-04-24');
    goTo(2);
    click('[data-activity-day=""]');
    expect(host.querySelector('[data-activity-id="activity:11"]')).not.toBeNull();
    expect(host.querySelector(junior)).toBeNull();
  });

  it.each(['da', 'en'] as const)(
    'keeps stale wishes after DOB change, focuses the exact age error and permits explicit removal (%s)',
    lang => {
      init(true, false, false, true, false, false, false, false, false, true);
      fill('#preview-language', lang);
      goTo(2);
      const row = '[data-activity-id="activity:10"]';
      expect(query<HTMLButtonElement>(row + ' .activity-bar').disabled).toBe(true);
      expect(query(row + ' .activity-unavailable').textContent).toContain(
        lang === 'da' ? 'Angiv din fødselsdato' : 'Enter your date of birth',
      );
      goTo(0);
      fill('#preview-practical-0-1', 'Test');
      fill('#preview-practical-0-2', '2009-03-24'); // exactly 18 on first festival day, even for later run
      fill('#preview-practical-0-3', 'test@example.invalid');
      click('#preview-practical-0-4');
      fill('#preview-practical-1-0', 'ask');
      goTo(1);
      click('#preview-entry-0-0');
      goTo(2);
      click('#preview-activity-0-0');
      expect(query<HTMLButtonElement>(row + ' .activity-bar').disabled).toBe(false);
      click(row + ' .activity-bar');
      expect(query<HTMLButtonElement>(row + ' [data-wish="4"]').disabled).toBe(false);
      click(row + ' [data-wish="4"]');
      goTo(0);
      fill('#preview-practical-0-2', '2009-03-25'); // birthday on run day, still 17 at start
      goTo(2);
      expect(query<HTMLButtonElement>(row + ' .activity-bar').disabled).toBe(true);
      expect(query(row + ' .activity-bar-choice').textContent).toContain(lang === 'da' ? 'SL' : 'GM');
      expect(query('.activity-stale').textContent).toContain('18');
      goTo(3);
      click('button.primary[type=submit]');
      const stale = http.expectOne('/api/signup/submit');
      expect(stale.request.body.signup.activity['activity:10']).toBe('4');
      stale.flush({
        token: null,
        result: {
          ...result,
          errors: { activity: [{ type: 'age_min', id: 'activity:10', min_age: 18, age: 17, activity: 1 }] },
        },
      });
      fixture.detectChanges();
      expect(query('.messages').textContent).toContain(
        lang === 'da' ? 'Minimumsalderen er 18 år' : 'The minimum age is 18',
      );
      click('.messages .error-link');
      fixture.detectChanges();
      expect(document.activeElement?.id).toBe('activity-stale-activity:10');
      click('.activity-stale button');
      expect(host.querySelector('.activity-stale')).toBeNull();
      goTo(3);
      click('button.primary[type=submit]');
      const corrected = http.expectOne('/api/signup/submit');
      expect(corrected.request.body.signup.activity).not.toHaveProperty('activity:10');
      corrected.flush({ token: 'test-reviewed', result });
      fixture.detectChanges();
      http.expectNone('/api/signup/confirm');
    },
  );

  it('does not offer Junior Plus a Friday game whose Saturday continuation overlaps a Junior game', () => {
    init(true, false, true, true, true, true);
    fill('#preview-practical-0-2', '2014-11-09');
    click('input[value="Juniordeltager"]');
    goTo(1);
    click('#preview-junior-0-1');
    goTo(3);
    click('[data-activity-day=""]');
    expect(host.querySelector('[data-activity-id="activity:13"]')).toBeNull();
    expect(host.querySelector('[data-activity-id="activity:17"]')).not.toBeNull();
  });

  it.each(['da', 'en'] as const)('explains which continuation day needs admission in %s', lang => {
    init();
    fill('#preview-language', lang);
    prepareReview('2');
    http.expectOne('/api/signup/submit').flush({
      token: null,
      result: {
        ...result,
        errors: { activity: [{ type: 'continuation_attendance', id: 'activity:10', day: '2027-03-26' }] },
      },
    });
    fixture.detectChanges();
    expect(query('.messages').textContent).toContain(
      lang === 'da' ? 'Vælg også indgang' : 'Add admission for that day',
    );
    expect(query('.messages').textContent).toContain('26');
    expect(query('.messages').textContent).not.toContain('continuation_attendance');
  });

  it.each(['da', 'en'] as const)('renders numeric Fælles selects and actionable duty errors in %s', lang => {
    init(true, false, false, false, false, false, false, false, true);
    fill('#preview-language', lang);
    goTo(3);
    for (let index = 0; index < 3; index++) {
      const field = query<HTMLSelectElement>('#preview-together-1-' + index);
      expect([...field.options].map(option => option.value)).toEqual([
        '',
        '0',
        '1',
        '2',
        '3',
        '4',
        '5',
        '6',
        '7',
        '8',
        '9',
        '10',
      ]);
      expect(field.options[1].text).toBe(lang === 'da' ? 'Ingen grænse' : 'No limit');
      fill('#preview-together-1-' + index, String(index + 1));
    }
    goTo(0);
    prepareReview();
    const submit = http.expectOne('/api/signup/submit');
    expect(submit.request.body.signup.together).toMatchObject({
      desired_diy_shifts: '1',
      gm_max: '2',
      rules_guide_max: '3',
    });
    submit.flush({
      token: null,
      result: {
        ...result,
        errors: {
          together: [{ type: 'min_selection', module: 'hero' }],
          activity: [
            { type: 'missing_task', id: 'together:gm', category: 'gm', module: 'activities' },
            { type: 'missing_task', id: 'together:rules', category: 'rules', module: 'activities' },
          ],
        },
      },
    });
    fixture.detectChanges();
    const messages = [...host.querySelectorAll<HTMLButtonElement>('.messages .error-link')];
    expect(messages.map(button => button.textContent)).toEqual(
      expect.arrayContaining([
        expect.stringContaining(lang === 'da' ? 'Vælg mindst 3 vagter' : 'Choose at least 3 shifts'),
        expect.stringContaining(lang === 'da' ? 'spilleder' : 'game master'),
        expect.stringContaining(lang === 'da' ? 'regelformidler' : 'rules facilitator'),
      ]),
    );
    expect(query('.messages').textContent).not.toContain('missing_task');
    messages[0].click();
    fixture.detectChanges();
    expect(query('#preview-section-together-0')).toBeTruthy();
    messages[1].click();
    fixture.detectChanges();
    expect(query('#preview-section-activity-1')).toBeTruthy();
  });

  it('uses neutral English overlap wording for a second-priority choice', () => {
    init();
    fill('#preview-language', 'en');
    prepareReview('2');
    const request = http.expectOne('/api/signup/submit');
    expect(request.request.body.signup.activity['activity:10']).toBe('2');
    request.flush({
      token: null,
      result: { ...result, errors: { activity: [{ type: 'exclusive_overlap', id: 'activity:10' }] } },
    });
    fixture.detectChanges();
    expect(query('.messages').textContent).toContain('same priority');
    expect(query('.messages').textContent).not.toContain('first-priority');
  });

  it('shows only eligible Junior activities and preserves a stale wish with a clear removal action', () => {
    init(true, false, true, true, true);
    fill('#preview-practical-0-2', '2014-11-09');
    click('input[value="Juniordeltager"]');
    goTo(3);
    expect(host.querySelectorAll('.activity-card-toggle')).toHaveLength(1);
    expect(host.textContent).toContain('Junior-test');
    expect(host.textContent).not.toContain('Kun ved åbning');
    click('.activity-card-toggle');
    expect(host.textContent).toContain('Kun ved åbning');
    expect(host.textContent).toContain('Høj lyd');
    fill('#preview-language', 'en');
    expect(host.textContent).toContain('Only on opening');
    expect(host.textContent).toContain('Loud sound');
    fill('#preview-language', 'da');
    click('.activity-bar');
    expect(
      [...host.querySelectorAll<HTMLButtonElement>('.activity-choice-buttons button')]
        .filter(o => !o.disabled)
        .map(o => o.dataset['wish']),
    ).toEqual(['1', '2', '3', '']);
    click('[data-wish="1"]');
    expect(query('.activity-bar-choice').textContent).toContain('1. prio');
    goTo(1);
    click('#preview-junior-0-1');
    goTo(3);
    click('[data-activity-day="2027-03-27"]');
    expect(host.querySelectorAll('.activity-card-toggle')).toHaveLength(2);
    expect(host.textContent).toContain('Questtest');
    expect(host.textContent).not.toContain('Scenarie');
    expect([...host.querySelectorAll('.activity-bar-time')].some(n => /01[:.]00/.test(n.textContent ?? ''))).toBe(true);
    goTo(0);
    click('input[value="Deltager"]');
    goTo(2);
    expect(query('.activity-stale').textContent).toContain('Junior-test');
    click('.activity-stale button');
    expect(host.querySelector('.activity-stale')).toBeNull();
  });

  it('rehydrates a selected meal and refuses to replace an unmatched existing food choice', () => {
    init(true, false, false, false, true);
    fill('#preview-id', '99');
    fill('#preview-code', '123456');
    click('.load button');
    http.expectOne('/api/signup/load').flush({ id: 99, signup: { 'food:8': '101' }, warnings: [], errors: [] });
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    goTo(3);
    expect(query<HTMLSelectElement>('#preview-food-0-0').value).toBe('101');

    fill('#preview-id', '100');
    fill('#preview-code', '234567');
    click('.load button');
    http.expectOne('/api/signup/load').flush({ id: 100, signup: { 'food:8': '900' }, warnings: [], errors: [] });
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    expect(query('.notice[role="alert"]').textContent).toContain('tidligere måltidsvalg mangler');
    goTo(4);
    expect(query<HTMLButtonElement>('button.primary[type=submit]').disabled).toBe(true);
    http.expectNone('/api/signup/submit');
  });

  it('uses the guarded read-only preview when public signup is closed and never sends input', async () => {
    routeData.staffPreview = true;
    fixture = TestBed.createComponent(SignupPreviewComponent);
    host = fixture.nativeElement as HTMLElement;
    http.expectOne({ method: 'GET', url: '/api/management/signup-form/preview' }).flush([
      {
        key: 'welcome',
        data: {
          title: labels('Gemte oplysninger', 'Saved details'),
          sections: [
            {
              items: [{ infosys_id: 'fornavn', type: 'text_input', text: labels('Fornavn', 'First name') }],
            },
          ],
        },
      },
      { key: 'wear', data: { title: labels('Wear', 'Wear'), sections: [{ module: 'wear' }] } },
    ]);
    http.expectOne('/api/signup/status').flush({ ...status, isSignupOpen: false, isLateSignup: false });
    http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
    http.expectOne('/api/signup/config/hero').flush({});
    http.expectOne('/api/signup/config/main').flush({});
    http.expectOne('/api/signup/wear').flush([]);
    fixture.detectChanges();

    expect(host.querySelector('h1')?.textContent).toContain('Forhåndsvisning af tilmelding');
    expect(host.textContent).toContain('Gemte oplysninger');
    expect(host.textContent).not.toContain('Tilmeldingen er lukket i denne database');
    expect(host.querySelector('#preview-code, button[type="submit"]')).toBeNull();
    expect(query<HTMLInputElement>('#preview-welcome-0-0').disabled).toBe(false);
    vi.useFakeTimers();
    try {
      fill('#preview-welcome-0-0', 'Synthetic text');
      const event = new Event('submit', { bubbles: true, cancelable: true });
      query<HTMLFormElement>('form').dispatchEvent(event);
      expect(event.defaultPrevented).toBe(true);
      fixture.detectChanges();
      expect(host.textContent).toContain('Ingen wear-produkter er tilgængelige');
      expect(host.querySelector('button[type="submit"]')).toBeNull();
      click('.step-actions .back');
      expect(query<HTMLInputElement>('#preview-welcome-0-0').value).toBe('Synthetic text');
      await vi.advanceTimersByTimeAsync(signupQuoteDebounceMs);
      http.expectNone(request => request.method !== 'GET' || request.url === '/api/signup/pages');
    } finally {
      vi.useRealTimers();
    }
  });

  it('explains a missing main configuration instead of showing an unusable staff form', () => {
    routeData.staffPreview = true;
    fixture = TestBed.createComponent(SignupPreviewComponent);
    host = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/management/signup-form/preview').flush([{ key: 'practical', data: { sections: [] } }]);
    http.expectOne('/api/signup/status').flush(status);
    http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
    http.expectOne('/api/signup/config/hero').flush({});
    http.expectOne('/api/signup/config/main').flush({}, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    expect(host.querySelector('[role="alert"]')?.textContent).toContain('hovedkonfiguration (main) mangler');
    expect(host.querySelector('form')).toBeNull();
    http.expectNone('/api/management/signup-form/preview/review');
  });

  it('uses two explicit pronoun choices in staff preview, reviews a canonical value and preserves it when editing', () => {
    routeData.staffPreview = true;
    fixture = TestBed.createComponent(SignupPreviewComponent);
    host = fixture.nativeElement as HTMLElement;
    http
      .expectOne('/api/management/signup-form/preview')
      .flush([
        { key: 'practical', data: { title: labels('Praktisk', 'Practical'), sections: [{ module: 'pronouns' }] } },
      ]);
    http.expectOne('/api/signup/status').flush({ ...status, isSignupOpen: false });
    http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
    http.expectOne('/api/signup/config/hero').flush({});
    http.expectOne('/api/signup/config/main').flush({});
    fixture.detectChanges();

    const first = '#preview-practical-0-0';
    const second = first + '-second';
    const secondOptions = () => [...query<HTMLSelectElement>(second).options].map(option => option.value);
    expect(query<HTMLSelectElement>(first).value).toBe('');
    expect(query<HTMLSelectElement>(first).required).toBe(true);
    expect(query<HTMLSelectElement>(second).required).toBe(false);
    expect(query<HTMLSelectElement>(second).disabled).toBe(true);
    expect(query('label[for="preview-practical-0-0"]').textContent).toContain('Første pronomen');
    expect(query('label[for="preview-practical-0-0-second"]').textContent).toContain('valgfrit');
    fill(first, 'ms');
    expect(query<HTMLSelectElement>(second).disabled).toBe(false);
    expect(query<HTMLSelectElement>(second).value).toBe('');
    expect(secondOptions()).not.toContain('ms');
    expect(secondOptions()).not.toContain('ask');
    fill(second, 'fo');
    fill(first, 'fo');
    expect(query<HTMLSelectElement>(second).value).toBe('');
    fill(second, 'ms');
    fill(first, 'ask');
    expect(query<HTMLSelectElement>(second).disabled).toBe(true);
    expect(query<HTMLSelectElement>(second).value).toBe('');
    fill(first, 'fs');
    fill(second, 'ms');
    fill(first, '');
    expect(query<HTMLSelectElement>(second).disabled).toBe(true);
    expect(query<HTMLSelectElement>(second).value).toBe('');
    fill(first, 'ms');
    fill(second, 'fo');
    fill('#preview-language', 'en');
    expect(query('label[for="preview-practical-0-0"]').textContent).toContain('First pronoun');
    expect(query<HTMLSelectElement>(first).selectedOptions[0].textContent).toContain('He');
    expect(query<HTMLSelectElement>(second).selectedOptions[0].textContent).toContain('Her');

    click('.step-actions .primary');
    const review = http.expectOne('/api/management/signup-form/preview/review');
    expect(review.request.body).toEqual({ signup: { practical: { pronouns: 'msfo' } }, lang: 'en' });
    review.flush(result);
    fixture.detectChanges();
    expect(query('.review-answers dd').textContent).toBe('He/Her');
    click('.review-step .back');
    expect(query<HTMLSelectElement>(first).value).toBe('ms');
    expect(query<HTMLSelectElement>(second).value).toBe('fo');
    http.expectNone('/api/signup/submit');
    http.expectNone('/api/signup/confirm');
  });

  it('only offers wear with a category price or regular-participant fallback, without silently dropping orders', () => {
    routeData.staffPreview = true;
    fixture = TestBed.createComponent(SignupPreviewComponent);
    host = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/management/signup-form/preview').flush([
      {
        key: 'welcome',
        data: {
          title: labels('Deltagertype', 'Participant type'),
          sections: [
            {
              items: [
                {
                  infosys_id: 'participant',
                  type: 'radio',
                  text: labels('Deltagertype', 'Participant type'),
                  options: [
                    { value: 'Deltager', text: labels('Deltager', 'Participant'), default: true },
                    { value: 'Juniordeltager', text: labels('Junior', 'Junior') },
                  ],
                },
              ],
            },
          ],
        },
      },
      { key: 'wear', data: { title: labels('Wear', 'Wear'), sections: [{ module: 'wear' }] } },
    ]);
    http.expectOne('/api/signup/status').flush({ ...status, isSignupOpen: false });
    http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
    http.expectOne('/api/signup/config/hero').flush({});
    http.expectOne('/api/signup/config/main').flush({});
    const item = { description: labels('', ''), position: 0, maxOrder: 3, isRequired: false, variants: [], images: [] };
    http.expectOne('/api/signup/wear').flush([
      { ...item, id: 1, name: labels('Krus', 'Mug'), prices: [{ participantCategoryId: 1, price: 150 }] },
      { ...item, id: 2, name: labels('Juniortrøje', 'Junior shirt'), prices: [{ participantCategoryId: 3, price: 0 }] },
    ]);
    fixture.detectChanges();
    click('.step-actions .advance');
    expect(host.querySelectorAll('.wear-item')).toHaveLength(1);
    expect(query('.wear-catalog').textContent).toContain('Krus');
    expect(query('.wear-catalog').textContent).not.toContain('Juniortrøje');
    click('.step-actions .back');
    click('input[value="Juniordeltager"]');
    click('.step-actions .advance');
    expect(host.querySelectorAll('.wear-item')).toHaveLength(2);
    expect(query('.wear-catalog').textContent).toContain('0,00\u00a0kr.');
    const junior = query<HTMLButtonElement>('#wear-add-2');
    junior.click();
    fixture.detectChanges();
    expect(query('.wear-order').textContent).toContain('Juniortrøje');
    click('.step-actions .back');
    click('input[value="Deltager"]');
    click('.step-actions .advance');
    expect(host.querySelectorAll('.wear-item')).toHaveLength(1);
    expect(query('.wear-order').textContent).toContain('Juniortrøje');
    expect(query('.wear-order [role="alert"]').textContent).toContain('Fjern bestillingen');
    click('.wear-order button');
    expect(host.querySelector('.wear-order')).toBeNull();
  });

  it.each([
    ['da', false],
    ['en', false],
    ['da', true],
    ['en', true],
  ] as const)(
    'shows existing issued Wear without controls, including retired and late items (%s, late=%s)',
    (lang, late) => {
      routeData.publicSignup = true;
      fixture = TestBed.createComponent(SignupPreviewComponent);
      host = fixture.nativeElement as HTMLElement;
      http.match(request => request.url.startsWith('/assets/i18n/')).forEach(request => request.flush({}));
      http.expectOne('/api/signup/pages').flush([
        { key: 'practical', order: 10 },
        { key: 'wear', order: 20 },
      ]);
      http.expectOne('/api/signup/pages/practical').flush({
        title: labels('Deltagertype', 'Participant type'),
        sections: [
          {
            items: [
              {
                infosys_id: 'participant',
                type: 'radio',
                text: labels('Deltagertype', 'Participant type'),
                options: [{ value: 'Deltager', text: labels('Deltager', 'Participant'), default: true }],
              },
            ],
          },
        ],
      });
      http.expectOne('/api/signup/pages/wear').flush({ title: labels('Wear', 'Wear'), sections: [{ module: 'wear' }] });
      http.expectOne('/api/signup/status').flush({ ...status, publicSignupReleased: true, isLateSignup: late });
      http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
      http.expectOne('/api/signup/config/hero').flush({});
      http.expectOne('/api/signup/config/main').flush({});
      http.expectOne('/api/signup/wear').flush([
        {
          id: 8,
          name: labels('Ny trøje', 'New shirt'),
          description: labels('', ''),
          position: 0,
          prices: [{ participantCategoryId: 1, price: 150 }],
          maxOrder: 3,
          isRequired: false,
          variants: [],
          images: [],
        },
      ]);
      fixture.detectChanges();
      fill('#preview-language', lang);
      http.match(request => request.url.startsWith('/assets/i18n/')).forEach(request => request.flush({}));
      click('#signup-retrieval-toggle');
      fill('#preview-id', '99');
      fill('#preview-code', '123456');
      click('.load button');
      http.expectOne('/api/signup/load').flush({
        id: 99,
        signup: {
          participant: 'Deltager',
          wear_orders: [
            {
              id: 701,
              wear_id: 9,
              amount: 2,
              price: 125,
              price_category: 3,
              is_received: true,
              attribute_ids: [20],
              attributes: { size: 20 },
              name: labels('Tidligere trøje', 'Earlier shirt'),
              attribute_names: [labels('Stor', 'Large')],
            },
            { id: 702, wear_id: 8, amount: 1, price: 150, price_category: 1, attributes: {} },
          ],
        },
        warnings: [],
        errors: [],
      });
      fixture.detectChanges();
      TestBed.tick();
      fixture.detectChanges();
      if (!late) goTo(1);
      const issued = query('[data-issued-order="701"]');
      expect(issued.textContent).toContain(lang === 'da' ? 'Tidligere trøje' : 'Earlier shirt');
      expect(issued.textContent).toContain(lang === 'da' ? 'Udleveret' : 'Issued');
      expect(issued.textContent).toContain(lang === 'da' ? '2 × Stor' : '2 × Large');
      expect(issued.textContent).toContain('250');
      expect(issued.querySelector('input,select,button')).toBeNull();
      if (late) {
        expect(host.querySelector('#wear-quantity-2')).toBeNull();
        expect(host.textContent).toContain(lang === 'da' ? 'ændre din tilmelding' : 'editing your signup');
        http.expectNone('/api/signup/submit');
        return;
      }
      fill('#wear-quantity-2', '2');
      query<HTMLInputElement>('#wear-quantity-2').dispatchEvent(new Event('change', { bubbles: true }));
      fixture.detectChanges();
      click('button.primary[type=submit]');
      const request = http.expectOne('/api/signup/submit');
      expect(request.request.body.signup.wear.wear_orders).toEqual([
        { id: 701, wear_id: 9, amount: 2, attributes: [20] },
        { wear_id: 8, amount: 2, attributes: {} },
      ]);
      request.flush({ token: 'synthetic-review-only', result });
      fixture.detectChanges();
      const review = [...host.querySelectorAll('.review-answers')].map(row => row.textContent).join(' ');
      expect(review).toContain(lang === 'da' ? 'Udleveret' : 'Issued');
      expect(review).toContain(lang === 'da' ? 'Tidligere trøje' : 'Earlier shirt');
      http.expectNone('/api/signup/confirm');
    },
  );

  it.each(['da', 'en'] as const)(
    'selects real Wear groups and keeps only compatible IDs in public review (%s)',
    lang => {
      routeData.publicSignup = true;
      fixture = TestBed.createComponent(SignupPreviewComponent);
      host = fixture.nativeElement as HTMLElement;
      http.match(request => request.url.startsWith('/assets/i18n/')).forEach(request => request.flush({}));
      http.expectOne('/api/signup/pages').flush([
        { key: 'practical', order: 10 },
        { key: 'wear', order: 20 },
      ]);
      http.expectOne('/api/signup/pages/practical').flush({
        title: labels('Deltagertype', 'Participant type'),
        sections: [
          {
            items: [
              {
                infosys_id: 'participant',
                type: 'radio',
                text: labels('Deltagertype', 'Participant type'),
                options: [
                  { value: 'Deltager', text: labels('Deltager', 'Participant'), default: true },
                  { value: 'Juniordeltager', text: labels('Junior', 'Junior') },
                ],
              },
            ],
          },
        ],
      });
      http.expectOne('/api/signup/pages/wear').flush({ title: labels('Wear', 'Wear'), sections: [{ module: 'wear' }] });
      http.expectOne('/api/signup/status').flush({ ...status, publicSignupReleased: true });
      http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
      http.expectOne('/api/signup/config/hero').flush({});
      http.expectOne('/api/signup/config/main').flush({});
      const attr = (id: number, da: string, en = da) => ({ id, name: labels(da, en), position: id });
      const sizes = [
        attr(60, '6XL'),
        attr(22, 'XXS'),
        attr(31, 'M'),
        attr(29, 'S'),
        attr(40, 'XL'),
        attr(45, '3XL'),
        attr(23, 'XS'),
        attr(35, 'L'),
        attr(44, 'XXL'),
      ];
      const infant = attr(70, 'Barn (1 år)', 'Child (1 year)');
      const ages = [
        attr(74, 'Barn (8-10 år)', 'Child (8-10 years)'),
        attr(71, 'Barn (2 år)', 'Child (2 years)'),
        attr(75, 'Barn (12-14 år)', 'Child (12-14 years)'),
        attr(73, 'Barn (4-6 år)', 'Child (4-6 years)'),
      ];
      const colors = [
        attr(11, 'Sort', 'Black'),
        attr(12, 'Flaskegrøn', 'Bottle green'),
        attr(13, 'Violet', 'Violet'),
        attr(14, 'Rød', 'Red'),
      ];
      const shared = { description: labels('', ''), position: 0, maxOrder: 3, images: [] };
      http.expectOne('/api/signup/wear').flush([
        {
          ...shared,
          id: 5,
          name: labels('T-shirt', 'T-shirt'),
          prices: [{ participantCategoryId: 1, price: 150 }],
          isRequired: false,
          variants: colors.map((color, index) => ({
            variant: 20 + index,
            kinds: [
              { kind: 'Color', attributes: [color] },
              {
                kind: 'Size',
                attributes:
                  index === 0 ? [...sizes, infant] : index === 1 ? sizes.filter(size => size.id !== 60) : sizes,
              },
            ],
          })),
        },
        {
          ...shared,
          id: 8,
          name: labels('Juniortrøje', 'Junior shirt'),
          prices: [{ participantCategoryId: 3, price: 0 }],
          isRequired: true,
          maxOrder: 1,
          variants: [
            {
              variant: 4,
              kinds: [
                { kind: 'Model', attributes: [attr(91, 'Barn', 'Child')] },
                { kind: 'Color', attributes: [attr(93, 'Turkis', 'Turquoise')] },
                { kind: 'Size', attributes: ages },
              ],
            },
            {
              variant: 9,
              kinds: [
                { kind: 'Model', attributes: [attr(92, 'Voksen', 'Adult')] },
                { kind: 'Color', attributes: [attr(93, 'Turkis', 'Turquoise')] },
                { kind: 'Size', attributes: sizes.filter(size => size.id !== 60) },
              ],
            },
          ],
        },
      ]);
      fixture.detectChanges();
      fill('#preview-language', lang);
      http.match(request => request.url.startsWith('/assets/i18n/')).forEach(request => request.flush({}));
      goTo(1);
      const options = (selector: string) =>
        [...query<HTMLSelectElement>(selector).options].map(option => option.textContent?.trim());
      click('#wear-add-5');
      expect(query('label[for="wear-variant-1"]').textContent).toBe(lang === 'da' ? 'Farve' : 'Color');
      expect(options('#wear-variant-1')).toEqual(
        lang === 'da'
          ? ['Vælg', 'Sort', 'Flaskegrøn', 'Violet', 'Rød']
          : ['Choose', 'Black', 'Bottle green', 'Violet', 'Red'],
      );
      expect(query<HTMLSelectElement>('#wear-variant-1').value).toBe('');
      expect(host.querySelector('#wear-attribute-1-Size')).toBeNull();
      fill('#wear-variant-1', '20');
      expect(host.querySelector('#wear-attribute-1-Color')).toBeNull();
      expect(options('#wear-attribute-1-Size')).toEqual([
        lang === 'da' ? 'Vælg' : 'Choose',
        lang === 'da' ? 'Barn (1 år)' : 'Child (1 year)',
        'XXS',
        'XS',
        'S',
        'M',
        'L',
        'XL',
        'XXL',
        '3XL',
        '6XL',
      ]);
      fill('#wear-attribute-1-Size', '60');
      fill('#wear-variant-1', '21');
      expect(query<HTMLSelectElement>('#wear-attribute-1-Size').value).toBe('');
      expect(options('#wear-attribute-1-Size')).not.toContain('6XL');
      expect(options('#wear-attribute-1-Size')).not.toContain(lang === 'da' ? 'Barn (1 år)' : 'Child (1 year)');
      fill('#wear-attribute-1-Size', '31');
      fill('#wear-variant-1', '22');
      expect(query<HTMLSelectElement>('#wear-attribute-1-Size').value).toBe('31');
      fill('#wear-variant-1', '21');
      goTo(0);
      click('input[value="Juniordeltager"]');
      goTo(1);
      click('#wear-add-8');
      expect(options('#wear-variant-2')).toEqual(
        lang === 'da' ? ['Vælg', 'Barn', 'Voksen'] : ['Choose', 'Child', 'Adult'],
      );
      fill('#wear-variant-2', '4');
      expect(query('.wear-order:last-child .wear-fixed').textContent).toContain(lang === 'da' ? 'Turkis' : 'Turquoise');
      expect(host.querySelector('#wear-attribute-2-Color')).toBeNull();
      expect(options('#wear-attribute-2-Size')).toEqual(
        lang === 'da'
          ? ['Vælg', 'Barn (2 år)', 'Barn (4-6 år)', 'Barn (8-10 år)', 'Barn (12-14 år)']
          : ['Choose', 'Child (2 years)', 'Child (4-6 years)', 'Child (8-10 years)', 'Child (12-14 years)'],
      );
      fill('#wear-attribute-2-Size', '74');
      fill('#wear-variant-2', '9');
      expect(query<HTMLSelectElement>('#wear-attribute-2-Size').value).toBe('');
      fill('#wear-attribute-2-Size', '22');
      click('button.primary[type=submit]');
      const request = http.expectOne('/api/signup/submit');
      expect(request.request.body.signup.wear.wear_orders).toEqual([
        { wear_id: 5, amount: 1, attributes: { color: 12, size: 31 } },
        { wear_id: 8, amount: 1, attributes: { model: 92, color: 93, size: 22 } },
      ]);
      request.flush({ token: 'synthetic-review-only', result });
      fixture.detectChanges();
      const review = [...host.querySelectorAll('.review-answers')].map(row => row.textContent).join(' ');
      expect(review).toContain(lang === 'da' ? 'Flaskegrøn' : 'Bottle green');
      expect(review).toContain(lang === 'da' ? 'Turkis' : 'Turquoise');
      click('.review-step .back');
      click('#signup-retrieval-toggle');
      click('#signup-retrieval-panel input[type="checkbox"]');
      fill('#preview-id', '99');
      fill('#preview-code', '123456');
      click('.load button');
      http.expectOne('/api/signup/load').flush({
        id: 99,
        signup: {
          participant: 'Juniordeltager',
          wear_orders: [
            { wear_id: 5, amount: 2, attributes: { color: 11, size: 60 } },
            { wear_id: 8, amount: 1, attributes: { model: 91, color: 93, size: 74 } },
          ],
        },
        warnings: [],
        errors: [],
      });
      fixture.detectChanges();
      TestBed.tick();
      fixture.detectChanges();
      goTo(1);
      expect(query<HTMLSelectElement>('#wear-variant-1').value).toBe('20');
      expect(query<HTMLSelectElement>('#wear-attribute-1-Size').value).toBe('60');
      expect(query<HTMLInputElement>('#wear-quantity-1').value).toBe('2');
      expect(query<HTMLSelectElement>('#wear-variant-2').value).toBe('4');
      expect(query<HTMLSelectElement>('#wear-attribute-2-Size').value).toBe('74');
      http.expectNone('/api/signup/confirm');
    },
  );

  it.each(['da', 'en'] as const)('filters grouped Junior age and allows unrelated Plus runs (%s)', lang => {
    init(true, false, true, true, true, false, false, false, false, true, true);
    fill('#preview-language', lang);
    fill('#preview-practical-0-2', '2014-11-09');
    click('input[value="Juniordeltager"]');
    goTo(3);
    click('[data-activity-day=""]');
    expect(host.querySelector('[data-activity-id="activity-group:101"]')).not.toBeNull();
    expect(host.querySelector('[data-activity-id="activity-group:102"]')).toBeNull();
    expect(host.querySelector('[data-activity-id="activity:19"]')).toBeNull();
    goTo(1);
    click('#preview-junior-0-1');
    goTo(3);
    click('[data-activity-day=""]');
    expect(host.querySelector('[data-activity-id="activity-group:101"]')).not.toBeNull();
    expect(host.querySelector('[data-activity-id="activity-group:102"]')).toBeNull();
    expect(host.querySelector('[data-activity-id="activity:19"]')).not.toBeNull();
    expect(host.querySelector('[data-activity-id="activity:20"]')).toBeNull();
    expect(host.querySelector('[data-activity-id="activity:11"]')).toBeNull();
  });

  it.each(['da', 'en'] as const)('uses inclusive maximum age in Junior Plus (%s)', lang => {
    init(true, false, true, true, true, false, false, false, false, true, true, true);
    fill('#preview-language', lang);
    fill('#preview-practical-0-2', '2014-11-09'); // 12
    click('input[value="Juniordeltager"]');
    goTo(1);
    click('#preview-junior-0-1');
    goTo(3);
    click('[data-activity-day=""]');
    expect(host.querySelector('[data-activity-id="activity-group:101"]')).not.toBeNull();
    expect(host.querySelector('[data-activity-id="activity-group:102"]')).toBeNull();
    expect(host.querySelector('[data-activity-id="activity:19"]')).not.toBeNull();
    expect(host.querySelector('[data-activity-id="activity:11"]')).toBeNull();
    goTo(0);
    fill('#preview-practical-0-2', '2015-11-09'); // 11, the maximum
    goTo(3);
    click('[data-activity-day=""]');
    expect(host.querySelector('[data-activity-id="activity-group:102"]')).not.toBeNull();
    expect(host.querySelector('[data-activity-id="activity:19"]')).toBeNull();
    goTo(0);
    fill('#preview-practical-0-2', '2017-11-09'); // 9, below the minimum
    goTo(3);
    click('[data-activity-day=""]');
    expect(host.querySelector('[data-activity-id="activity-group:102"]')).toBeNull();
  });

  it('retains a full automatic group player wish and permits priority editing, but not a new player wish', () => {
    init(true, false, true, true, true, false, false, false, false, false, true, false, true);
    fill('#preview-practical-0-2', '2014-11-09');
    click('input[value="Juniordeltager"]');
    goTo(3);
    click('[data-activity-day="2027-03-27"]');
    const group = '[data-activity-id="activity-group:101"]';
    expect(query<HTMLButtonElement>(group + ' .activity-bar').disabled).toBe(true);
    goTo(0);
    fill('#preview-id', '99');
    fill('#preview-code', '123456');
    click('.load button');
    http.expectOne('/api/signup/load').flush({
      id: 99,
      signup: {
        participant: 'Juniordeltager',
        birthdate: '2014-11-09',
        'activity-group:101': '1',
      },
      warnings: [],
      errors: [],
    });
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    goTo(3);
    click('[data-activity-day="2027-03-27"]');
    click(group + ' .activity-bar');
    expect(query<HTMLButtonElement>(group + ' [data-wish="2"]').disabled).toBe(false);
    expect(query<HTMLButtonElement>(group + ' [data-wish="4"]').disabled).toBe(true);
    click(group + ' [data-wish="2"]');
    expect(query(group + ' .activity-bar').getAttribute('aria-label')).toContain('2');
  });

  it('retains an existing ordinary gap preference until the Junior Plus participant explicitly removes it', () => {
    init(true, false, true, true, true, false, false, false, false, false, true);
    fill('#preview-language', 'da');
    fill('#preview-id', '99');
    fill('#preview-code', '123456');
    click('.load button');
    http.expectOne('/api/signup/load').flush({
      id: 99,
      signup: {
        participant: 'Juniordeltager',
        birthdate: '2014-11-09',
        'junior:plus': 'on',
        'activity:20': '1',
      },
      warnings: [],
      errors: [],
    });
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    goTo(3);
    click('[data-activity-day="2027-03-27"]');
    const row = '[data-activity-id="activity:20"]';
    // A stale selected bar remains openable only so it can be cleared; new priorities are disabled.
    expect(query(row + ' .activity-unavailable').textContent).toContain('Ikke tilgængelig');
    click(row + ' .activity-bar');
    expect(query<HTMLButtonElement>(row + ' [data-wish="2"]').disabled).toBe(true);
    expect(query(row + ' .activity-bar-choice').textContent).toContain('1');
    const remove = '[id="activity-stale-activity:20"]';
    expect(host.querySelector(remove)).not.toBeNull();
    click(remove);
    expect(host.querySelector(remove)).toBeNull();
    expect(host.querySelector(row)).toBeNull();
  });

  it.each(['da', 'en'] as const)(
    'protects the loaded assigned Junior group and uses actual candidate conflicts (%s)',
    lang => {
      init(true, false, true, true, true, false, false, false, false, false, true);
      fill('#preview-language', lang);
      fill('#preview-id', '99');
      fill('#preview-code', '123456');
      click('.load button');
      http.expectOne('/api/signup/load').flush({
        id: 99,
        signup: {
          participant: 'Juniordeltager',
          birthdate: '2014-11-09',
          'junior:plus': 'on',
          'activity-group:101': '1',
        },
        assignedJuniorGroupIds: [101],
        warnings: [],
        errors: [],
      });
      fixture.detectChanges();
      TestBed.tick();
      fixture.detectChanges();
      goTo(3);
      click('[data-activity-day="2027-03-27"]');
      const group = '[data-activity-id="activity-group:101"]';
      // The logical programme envelope blocks ordinary Plus choices during the gap too.
      expect(query(group + ' .activity-bar-time').textContent).toContain(lang === 'da' ? '11.00–16.00' : '11:00–16:00');
      expect(query(group).querySelectorAll('.activity-bar')).toHaveLength(1);
      expect(query(group).textContent).toContain(lang === 'da' ? 'Tildelt plads' : 'Assigned place');
      expect(host.querySelector('[data-activity-id="activity:15"]')).toBeNull();
      expect(host.querySelector('[data-activity-id="activity:16"]')).toBeNull(); // actual candidate window conflict
      expect(host.querySelector('[data-activity-id="activity:20"]')).toBeNull(); // gap within Junior programme
      expect(host.querySelector('[data-activity-id="activity:17"]')).not.toBeNull(); // no fictitious all-day conflict
      click(group + ' .activity-bar');
      expect(query<HTMLButtonElement>(group + ' [data-wish=""]').disabled).toBe(true);
      expect(query<HTMLButtonElement>(group + ' [data-wish="4"]').disabled).toBe(true);
      expect(query<HTMLButtonElement>(group + ' [data-wish="2"]').disabled).toBe(false);
      click(group + ' [data-wish="2"]');
      expect(query(group + ' .activity-bar').getAttribute('aria-label')).toContain('2');
    },
  );

  it.each(['da', 'en'] as const)(
    'chooses a named Junior game once per day without exposing member times (%s)',
    lang => {
      routeData.staffPreview = true;
      fixture = TestBed.createComponent(SignupPreviewComponent);
      host = fixture.nativeElement as HTMLElement;
      http.expectOne('/api/management/signup-form/preview').flush([
        {
          key: 'practical',
          data: {
            title: labels('Deltagertype', 'Participant type'),
            sections: [
              {
                items: [
                  {
                    infosys_id: 'participant',
                    type: 'radio',
                    text: labels('Deltagertype', 'Participant type'),
                    options: [
                      { value: 'Deltager', text: labels('Voksen', 'Adult'), default: true },
                      { value: 'Juniordeltager', text: labels('Junior', 'Junior') },
                    ],
                  },
                ],
              },
            ],
          },
        },
        { key: 'activity', data: { title: labels('Aktiviteter', 'Activities'), sections: [{ module: 'activities' }] } },
      ]);
      http.expectOne('/api/signup/status').flush({ ...status, conventionEnd: '2027-03-28' });
      http.expectOne('/api/signup/config/hero').flush({});
      http.expectOne('/api/signup/config/main').flush({});
      http.expectOne('/api/signup/config/activities').flush({
        junior_min: '2',
        choices: { prio: { da: ['1', '2'], en: ['1', '2'] } },
      });
      const day = '2027-03-27';
      const candidateWindows = [
        { startsAt: day + 'T09:00:00Z', endsAt: day + 'T10:00:00Z' },
        { startsAt: day + 'T12:00:00Z', endsAt: day + 'T13:00:00Z' },
      ];
      http.expectOne('/api/signup/activities').flush({
        activities: [
          { id: 1, type: 'Junior', title: labels('Eventyr', 'Adventure'), canSignUp: true, maxPlayersPerTeam: 5 },
          { id: 2, type: 'Junior', title: labels('Gåder', 'Puzzles'), canSignUp: true, maxPlayersPerTeam: 5 },
          { id: 3, type: 'Junior', title: labels('Fuldt spil', 'Full game'), canSignUp: true, maxPlayersPerTeam: 5 },
        ],
        runs: [],
        juniorGroups: [
          { id: 101, activityId: 1, day, playerSignups: 0, maxPlayerWishes: 1, candidateWindows },
          { id: 102, activityId: 2, day, playerSignups: 0, maxPlayerWishes: 0, candidateWindows },
          { id: 103, activityId: 3, day, playerSignups: 1, maxPlayerWishes: 1, candidateWindows },
        ],
      });
      fixture.detectChanges();
      fill('#preview-language', lang);
      goTo(1);
      expect(host.querySelector('[data-activity-id="activity-group:101"]')).toBeNull();
      goTo(0);
      click('input[value="Juniordeltager"]');
      goTo(1);
      expect(query('#junior-requirement-activity').textContent).toContain(lang === 'da' ? 'mindst 2' : 'at least 2');
      expect(host.querySelectorAll('[data-activity-id="activity-group:101"]')).toHaveLength(1);
      expect(host.querySelectorAll('[data-activity-id^="activity:"]')).toHaveLength(0);
      const first = '[data-activity-id="activity-group:101"]';
      const second = '[data-activity-id="activity-group:102"]';
      expect(query<HTMLButtonElement>('[data-activity-id="activity-group:103"] .activity-bar').disabled).toBe(true);
      click(first + ' .activity-card-toggle');
      const detail = query(first + ' .activity-detail').textContent;
      expect(detail).toContain(lang === 'da' ? 'Tid tildeles af Junior' : 'Time assigned by Junior');
      expect(detail).not.toMatch(/\d{2}[:.]\d{2}/);
      click(first + ' .activity-bar');
      click(first + ' [data-wish="1"]');
      click(second + ' .activity-bar');
      click(second + ' [data-wish="1"]');
      expect(query('#junior-requirement-activity').textContent).toContain(lang === 'da' ? 'Valgt: 2' : 'Selected: 2');
      click(first + ' .activity-bar');
      click(first + ' [data-wish="2"]');
      expect(query('#junior-requirement-activity').textContent).toContain(lang === 'da' ? 'Valgt: 2' : 'Selected: 2');
      click('.step-actions .primary');
      const review = http.expectOne('/api/management/signup-form/preview/review');
      expect(review.request.body.signup.activity).toEqual({ 'activity-group:101': '2', 'activity-group:102': '1' });
      review.flush({ ...result, categories: {} });
      fixture.detectChanges();
      const rows = [...host.querySelectorAll('.review-answers dt')].map(row => row.textContent ?? '');
      const selected = rows.filter(row => row.includes(lang === 'da' ? 'Eventyr' : 'Adventure'));
      expect(selected).toHaveLength(1);
      expect(selected[0]).toContain(lang === 'da' ? 'Tid tildeles af Junior' : 'Time assigned by Junior');
      expect(selected[0]).not.toMatch(/\d{2}[:.]\d{2}/);
      http.expectNone('/api/signup/confirm');
    },
  );

  it.each(['da', 'en'] as const)('explains Junior and wear requirements and distinguishes review times (%s)', lang => {
    routeData.staffPreview = true;
    fixture = TestBed.createComponent(SignupPreviewComponent);
    host = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/management/signup-form/preview').flush([
      {
        key: 'practical',
        data: {
          title: labels('Deltagertype', 'Participant type'),
          sections: [
            {
              items: [
                {
                  infosys_id: 'participant',
                  type: 'radio',
                  text: labels('Deltagertype', 'Participant type'),
                  options: [
                    { value: 'Deltager', text: labels('Voksen', 'Adult'), default: true },
                    { value: 'Juniordeltager', text: labels('Junior', 'Junior') },
                  ],
                },
              ],
            },
          ],
        },
      },
      { key: 'activity', data: { title: labels('Aktiviteter', 'Activities'), sections: [{ module: 'activities' }] } },
      { key: 'wear', data: { title: labels('Wear', 'Wear'), sections: [{ module: 'wear' }] } },
    ]);
    http.expectOne('/api/signup/status').flush({ ...status, isSignupOpen: false });
    http.expectOne('/api/signup/config/hero').flush({});
    http.expectOne('/api/signup/config/main').flush({});
    http.expectOne('/api/signup/config/activities').flush({
      junior_min: '3',
      choices: { prio: { da: ['1', '2', '3'], en: ['1', '2', '3'] } },
    });
    http.expectOne('/api/signup/activities').flush({
      activities: [{ id: 1, type: 'Junior', title: labels('Eventyr', 'Adventure'), canSignUp: true }],
      runs: [
        { id: 10, activityId: 1, day: '2027-03-24', startsAt: '2027-03-24T08:00:00Z', endsAt: '2027-03-24T09:00:00Z' },
        { id: 11, activityId: 1, day: '2027-03-24', startsAt: '2027-03-24T11:00:00Z', endsAt: '2027-03-24T12:00:00Z' },
        { id: 12, activityId: 1, day: '2027-03-25', startsAt: '2027-03-25T10:00:00Z', endsAt: '2027-03-25T11:00:00Z' },
      ],
    });
    http.expectOne('/api/signup/wear').flush([
      {
        id: 8,
        name: labels('Juniortrøje', 'Junior shirt'),
        description: labels('', ''),
        prices: [{ participantCategoryId: 3, price: 0 }],
        maxOrder: 1,
        isRequired: true,
        variants: [],
        images: [],
      },
    ]);
    fixture.detectChanges();
    fill('#preview-language', lang);
    goTo(1);
    expect(host.querySelector('#junior-requirement-activity')).toBeNull();
    goTo(0);
    click('input[value="Juniordeltager"]');
    goTo(1);
    const hint = () => query('#junior-requirement-activity').textContent;
    expect(hint()).toContain(lang === 'da' ? 'mindst 3' : 'at least 3');
    click('[data-activity-day="2027-03-24"]');
    click('[data-activity-id="activity:10"] .activity-bar');
    click('[data-activity-id="activity:10"] [data-wish="1"]');
    click('[data-activity-id="activity:11"] .activity-bar');
    click('[data-activity-id="activity:11"] [data-wish="2"]');
    click('[data-activity-day="2027-03-25"]');
    expect(hint()).toContain(lang === 'da' ? 'Valgt: 2' : 'Selected: 2');
    goTo(2);
    click('.step-actions .primary');
    const review = http.expectOne('/api/management/signup-form/preview/review');
    expect(review.request.body.signup.activity).toEqual({ 'activity:10': '1', 'activity:11': '2' });
    review.flush({
      ...result,
      errors: {
        activity: [{ type: 'missing_junior', module: 'activities', minimum: 3, accepted: 1 }],
        wear: [{ type: 'required_wear', module: 'wear', wear_id: 8 }],
      },
    });
    fixture.detectChanges();
    const messages = () => query('.messages').textContent;
    expect(messages()).toContain(lang === 'da' ? '1 af mindst 3 gyldige' : '1 of at least 3 valid');
    expect(messages()).toContain(lang === 'da' ? 'Juniortrøje' : 'Junior shirt');
    expect(messages()).not.toContain('missing_junior');
    expect(messages()).not.toContain('required_wear');
    expect(messages()).not.toContain(lang === 'da' ? 'størrelse' : 'size');
    click('.messages .error-link');
    expect(hint()).toContain(lang === 'da' ? 'Valgt: 2' : 'Selected: 2');
    click('[data-activity-day="2027-03-24"]');
    expect(query('[data-activity-id="activity:10"] .activity-bar').getAttribute('aria-label')).toContain('1');
    click('[data-activity-day="2027-03-25"]');
    click('[data-activity-id="activity:12"] .activity-bar');
    click('[data-activity-id="activity:12"] [data-wish="3"]');
    goTo(2);
    click('.step-actions .primary');
    http.expectOne('/api/management/signup-form/preview/review').flush({
      ...result,
      errors: { wear: [{ type: 'required_wear', module: 'wear', wear_id: 8 }] },
    });
    fixture.detectChanges();
    click('.messages .error-link');
    click('#wear-add-8');
    click('.step-actions .primary');
    const complete = http.expectOne('/api/management/signup-form/preview/review');
    expect(complete.request.body.signup.activity).toEqual({
      'activity:10': '1',
      'activity:11': '2',
      'activity:12': '3',
    });
    expect(complete.request.body.signup.wear.wear_orders).toEqual([{ wear_id: 8, amount: 1, attributes: {} }]);
    complete.flush({ ...result, categories: {} });
    fixture.detectChanges();
    const activities = [...host.querySelectorAll('.review-answers dt')]
      .filter(row => row.textContent?.includes(lang === 'da' ? 'Eventyr' : 'Adventure'))
      .map(row => row.textContent?.trim());
    expect(activities).toHaveLength(3);
    expect(new Set(activities).size).toBe(3);
    expect(activities[0]).toMatch(/24.*09[:.]00/);
    expect(activities[1]).toMatch(/24.*12[:.]00/);
    expect(activities[2]).toMatch(/25.*11[:.]00/);
    http.expectNone('/api/signup/submit');
    http.expectNone('/api/signup/confirm');
    http.expectNone('/api/management/signup-form/preview/confirmation-email');
  });

  const testEmailDeliveries = ['none', 'sent', 'uncertain', 'unavailable', 'template'];
  it.each(testEmailDeliveries)('staff preview optional test email (%s)', delivery => {
    const sendMail = delivery !== 'none';
    routeData.staffPreview = true;
    fixture = TestBed.createComponent(SignupPreviewComponent);
    host = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/management/signup-form/preview').flush([
      {
        key: 'welcome',
        data: {
          title: labels('Dine oplysninger', 'Your details'),
          sections: [
            {
              items: [
                { infosys_id: 'fornavn', type: 'text_input', text: labels('Fornavn', 'First name') },
                {
                  infosys_id: 'participant',
                  type: 'radio',
                  text: labels('Deltagertype', 'Participant type'),
                  options: [{ value: 'Deltager', text: labels('Deltager', 'Participant'), default: true }],
                },
              ],
            },
          ],
        },
      },
      { key: 'wear', data: { title: labels('Wear', 'Wear'), sections: [{ module: 'wear' }] } },
    ]);
    http.expectOne('/api/signup/status').flush({ ...status, isSignupOpen: false });
    http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
    http.expectOne('/api/signup/config/hero').flush({});
    http.expectOne('/api/signup/config/main').flush({});
    http.expectOne('/api/signup/wear').flush([
      {
        id: 5,
        name: labels('Festivaltrøje', 'Festival shirt'),
        description: labels('Fiktivt wear', 'Fictional wear'),
        prices: [{ participantCategoryId: 1, price: 70 }],
        maxOrder: 3,
        isRequired: false,
        variants: [
          {
            variant: 1,
            kinds: [
              { kind: 'Color', attributes: [{ id: 8, name: labels('Grøn', 'Green'), position: 0 }] },
              { kind: 'Size', attributes: [{ id: 9, name: labels('M', 'M'), position: 0 }] },
            ],
          },
        ],
        images: [],
      },
    ]);
    fixture.detectChanges();
    fill('#preview-welcome-0-0', 'Fiktiv');
    click('.step-actions .advance');
    click('.wear-item button');
    expect(host.querySelector('#wear-attribute-1-Color')).toBeNull();
    expect(host.querySelector('#wear-attribute-1-Size')).toBeNull();
    expect(query('.wear-order').textContent).toContain('Farve: Grøn');
    expect(query('.wear-order').textContent).toContain('Størrelse: M');
    const review = [...host.querySelectorAll<HTMLButtonElement>('.step-actions button')].find(b =>
      b.textContent?.includes('Gennemgå tilmeldingen'),
    );
    expect(review).toBeTruthy();
    review?.click();
    const request = http.expectOne('/api/management/signup-form/preview/review');
    expect(request.request.body.signup.welcome.fornavn).toBe('Fiktiv');
    expect(request.request.body.signup.wear.wear_orders).toEqual([
      { wear_id: 5, amount: 1, attributes: { color: 8, size: 9 } },
    ]);
    request.flush({ ...result, total: 500 });
    fixture.detectChanges();
    expect(host.textContent).toContain('Fiktiv');
    expect(host.textContent).toContain('Festivaltrøje');
    expect(host.textContent).toContain('Grøn');
    expect(host.textContent).toContain('Restbeløb');
    expect(query<HTMLInputElement>('#send-test-confirmation-email').checked).toBe(true);
    http.expectNone('/api/management/signup-form/preview/confirmation-email');
    if (!sendMail) click('#send-test-confirmation-email');
    click('.price-summary button.primary');
    if (sendMail) {
      const mail = http.expectOne('/api/management/signup-form/preview/confirmation-email');
      expect(mail.request.body.signup).toEqual(request.request.body.signup);
      expect(mail.request.body.reviewedTotal).toBe(500);
      expect(mail.request.body.attemptId).toBeTruthy();
      expect(mail.request.body.recipient).toBeUndefined();
      if (delivery === 'unavailable') {
        mail.flush({ reason: 'testDeliveryUnavailable' }, { status: 503, statusText: 'Service Unavailable' });
      } else if (delivery === 'template') {
        mail.flush({ reason: 'templateNeedsReview' }, { status: 409, statusText: 'Conflict' });
      } else {
        mail.flush({ status: delivery });
      }
      fixture.detectChanges();
      expect(host.textContent).toContain(
        delivery === 'sent'
          ? 'Testmailen er afleveret til mailserveren'
          : delivery === 'uncertain'
            ? 'Afsendelsen kunne ikke bekræftes'
            : delivery === 'template'
              ? 'Den valgte bekræftelsesskabelon mangler påkrævet indhold'
              : 'SMTP eller Fastasys’ HTTPS-adresse er ikke konfigureret',
      );
      http.expectNone('/api/management/signup-form/preview/confirmation-email');
    } else {
      http.expectNone('/api/management/signup-form/preview/confirmation-email');
      expect(host.textContent).toContain('Ingen mail er sendt');
    }
    expect(host.textContent).toContain('Testbekræftelse');
    expect(host.textContent).toContain('Ingen deltager, tilmelding eller betaling er oprettet');
    http.expectNone('/api/signup/submit');
    http.expectNone('/api/signup/confirm');
    http.expectNone(req => req.url.startsWith('/api/public/payments/'));
  });

  it('keeps independent nights, equal dorm preferences and a note while blocking non-organizer selection', () => {
    init(true, false, false, true);
    fill('#preview-practical-0-1', 'Fiktiv');
    fill('#preview-practical-0-2', '1990-05-01');
    click('#preview-practical-0-4');
    fill('#preview-practical-1-0', 'ask');
    next();
    click('#preview-entry-0-0');
    expect(host.querySelector('.dorm-grid')).toBeNull();
    click('#preview-entry-1-1');
    click('#preview-entry-1-2');
    click('.dorm[data-area="sober"] input');
    expect(query<HTMLInputElement>('.dorm[data-area="organizer"] input').disabled).toBe(true);
    expect(query<HTMLInputElement>('.dorm[data-area="regular"] input').checked).toBe(false);
    click('.dorm[data-area="regular"] label');
    expect(query('.dorm-grid').textContent).not.toContain('som reserve');
    fill('#preview-entry-2-4', 'Sover gerne sammen med en ven');
    next();
    next();
    next();
    const submit = http.expectOne('/api/signup/submit');
    expect(submit.request.body.signup.entry).toMatchObject({
      'sleeping:1': 'on',
      'sleeping:2': 'on',
      'sleeping_area:regular': 'on',
      'sleeping_area:sober': 'on',
      'note:sleeping': 'Sover gerne sammen med en ven',
    });
    expect(submit.request.body.signup.entry['sleeping_area:organizer']).toBeUndefined();
    submit.flush(result);
  });

  it('allows the organizer dorm when the organizer category is selected', () => {
    init(true, false, false, true);
    fill('#preview-practical-0-1', 'Fiktiv');
    fill('#preview-practical-0-2', '1990-05-01');
    click('#preview-practical-0-0 input[value="Arrangør"]');
    click('#preview-practical-0-4');
    fill('#preview-practical-1-0', 'ask');
    next();
    click('#preview-entry-1-1');
    const organizer = '.dorm[data-area="organizer"] input';
    expect(query<HTMLInputElement>(organizer).disabled).toBe(false);
    click(organizer);
    expect(query<HTMLInputElement>(organizer).checked).toBe(true);
  });

  it('disables every non-Family dorm under 15 and respects the configured all-nights Family ticket', () => {
    init(true, false, false, true);
    fill('#preview-practical-0-1', 'Fiktiv');
    fill('#preview-practical-0-2', '2013-04-15');
    click('#preview-practical-0-4');
    fill('#preview-practical-1-0', 'ask');
    next();
    click('#preview-entry-1-1');
    expect(query<HTMLInputElement>('.dorm[data-area="family"] input').disabled).toBe(true);
    click('#preview-entry-1-0');
    expect(query<HTMLInputElement>('.dorm[data-area="family"] input').disabled).toBe(false);
    expect(query<HTMLInputElement>('#preview-entry-1-1').checked).toBe(false);
    for (const kind of ['regular', 'sober', 'organizer']) {
      expect(query<HTMLInputElement>('.dorm[data-area="' + kind + '"] input').disabled).toBe(true);
    }
    click('.dorm[data-area="family"] input');
    expect(query('.dorm-grid').textContent).not.toContain('som reserve');
    expect(query('.dorm-policy').textContent).toContain('ledsagende voksen');
  });

  it.each([
    {
      lang: 'da',
      total: 25,
      lines: [{ key: 'parent', value: 'on', price: 25 }],
      expected: [['Fastaval Junior – voksen (forælder eller spilleder)', '25,00\u00a0kr.']],
    },
    {
      lang: 'en',
      total: 25,
      lines: [{ key: 'parent', value: 'on', price: 25 }],
      expected: [['Fastaval Junior – adult (parent or game master)', 'DKK\u00a025.00']],
    },
    ...['da', 'en'].flatMap(lang =>
      [0, 500, 1234].map(price => ({
        lang,
        total: price,
        lines: [
          ...(price === 0 ? [{ key: 'entry:partout', value: 'on', price: 0 }] : []),
          { key: 'sleeping:partout', value: 'on', price },
          { key: 'sleeping_area:family', value: 'on', price: 0 },
        ],
        expected: [
          ...(price === 0
            ? [[lang === 'da' ? 'Partout' : 'All days', lang === 'da' ? '0,00\u00a0kr.' : 'DKK\u00a00.00']]
            : []),
          [
            lang === 'da' ? 'FastaFamily – alle nætter' : 'FastaFamily – all nights',
            lang === 'da'
              ? price === 1234
                ? '1.234,00\u00a0kr.'
                : `${price},00\u00a0kr.`
              : price === 1234
                ? 'DKK\u00a01,234.00'
                : `DKK\u00a0${price}.00`,
          ],
        ],
      })),
    ),
  ])('renders server ticket lines in $lang, total $total', ({ lang, total, lines, expected }) => {
    routeData.staffPreview = true;
    fixture = TestBed.createComponent(SignupPreviewComponent);
    host = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/management/signup-form/preview').flush([
      {
        key: 'entry',
        data: {
          title: labels('Indgang', 'Entry'),
          sections: [
            { items: [{ infosys_id: 'entry:partout', type: 'checkbox', text: labels('Partout', 'All days') }] },
            ...lodgingSections,
          ],
        },
      },
    ]);
    http.expectOne('/api/signup/status').flush({ ...status, isSignupOpen: false });
    http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
    http.expectOne('/api/signup/config/hero').flush({});
    http.expectOne('/api/signup/config/main').flush({ age_kid: 15 });
    fixture.detectChanges();
    fill('#preview-language', lang);
    click('.step-actions .primary');
    http.expectOne('/api/management/signup-form/preview/review').flush({
      errors: {},
      paid: 0,
      total,
      categories: {
        entry: [
          ...lines,
          { key: 'note:sleeping', value: 'Synthetic note', price: 0 },
          { key: 'sub_total', value: total },
        ],
      },
    });
    fixture.detectChanges();
    const rows = [...host.querySelectorAll('.price-summary .breakdown > div')];
    expect(
      rows.map(row => [row.querySelector('dt')?.textContent?.trim(), row.querySelector('dd')?.textContent?.trim()]),
    ).toEqual(expected);
    http.expectNone('/api/signup/submit');
    http.expectNone('/api/signup/confirm');
    http.expectNone('/api/management/signup-form/preview/confirmation-email');
  });

  it('is absent by default and cannot open outside explicitly configured loopback development', () => {
    expect(signupPreviewRoutes).toEqual([]);
    expect(canOpenSignupPreview(false, true, 'localhost')).toBe(false);
    expect(canOpenSignupPreview(true, false, 'localhost')).toBe(false);
    expect(canOpenSignupPreview(true, true, 'fastaval.dk')).toBe(false);
    expect(canOpenSignupPreview(true, true, '127.0.0.1')).toBe(true);
  });

  it('shows API order, sends the reviewed 430 DKK fixture shape, confirms once and reloads by code', () => {
    init();
    expect([...host.querySelectorAll('.step-rail .step-link strong')].map(node => node.textContent?.trim())).toEqual([
      'Dine oplysninger',
      'Indgang',
      'Aktiviteter',
      'Helte',
    ]);
    fill('#preview-language', 'en');
    expect(host.querySelector('.page h2')?.textContent?.trim()).toBe('Your details');
    prepareReview();

    const submit = http.expectOne('/api/signup/submit');
    expect(submit.request.body).toEqual({
      lang: 'en',
      signup: {
        practical: {
          participant: 'Deltager',
          fornavn: 'Test',
          birthdate: '1990-05-01',
          email: 'test@example.invalid',
          gdpr_accept: 'on',
          pronouns: 'ask',
        },
        entry: { 'entry:partout': 'on' },
        activity: { 'activity_language:dansk': 'on', 'activity:10': '1' },
        together: { 'hero:2027-03-25-morning': 'on' },
      },
    });
    http.expectNone('/api/signup/confirm');
    submit.flush({ token: 'preview-quote', result });
    fixture.detectChanges();
    expect(host.querySelector('.price-summary')?.textContent).toMatch(/DKK\s*430\.00/);
    expect(host.querySelector('.review-steps')?.textContent).toContain('Morning · Thursday 25 March');
    expect(host.querySelector('.price-summary .breakdown')?.textContent).not.toContain('Fornavn');
    expect(host.querySelectorAll('.price-summary .breakdown > div')).toHaveLength(2);

    click('.price-summary button');
    const confirm = http.expectOne('/api/signup/confirm');
    expect(confirm.request.body).toEqual({ token: 'preview-quote' });
    expect(host.querySelector('.summary button')).toBeNull();
    confirm.flush({ result, info: { id: 99, password: '987654' } });
    fixture.detectChanges();
    expect(host.querySelector('.summary')?.textContent).toContain('Signup confirmed');
    expect(host.querySelector('.summary')?.textContent).toContain('987654');
    http.expectNone('/api/signup/confirm');

    expect(host.querySelector('.summary')?.textContent).toContain('A payment link is not available yet.');
    expect(host.querySelector('.summary app-button a')).toBeNull();
    click('.summary > button');
    fill('#preview-id', '99');
    fill('#preview-code', '987654');
    click('.load button');
    const load = http.expectOne('/api/signup/load');
    expect(load.request.body).toEqual({ id: '99', password: '987654' });
    expect(host.querySelector<HTMLInputElement>('#preview-code')?.value).toBe('');
    load.flush({
      id: 99,
      signup: { fornavn: 'Test', 'activity:10': '1', gdpr_accept: 'on', pronouns: 'foms' },
      warnings: [],
      errors: [],
    });
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    expect(host.textContent).toContain('Editing participant');
    expect(host.querySelector<HTMLInputElement>('#preview-practical-0-1')?.value).toBe('Test');
    expect(host.querySelector<HTMLInputElement>('#preview-practical-0-4')?.checked).toBe(false);
    expect(query<HTMLSelectElement>('#preview-practical-1-0').value).toBe('fo');
    expect(query<HTMLSelectElement>('#preview-practical-1-0-second').value).toBe('ms');
  });

  it.each([
    ['da', 'Brug kun cifre.'],
    ['en', 'Use digits only.'],
  ])('keeps leading zeroes and renders a server digits-only error in %s', (lang, message) => {
    init(true, true);
    fill('#preview-language', lang);
    const input = query<HTMLInputElement>('#preview-practical-0-5');
    expect(input.type).toBe('text');
    expect(input.inputMode).toBe('numeric');
    fill('#preview-practical-0-5', '0042');
    prepareReview();
    const submit = http.expectOne('/api/signup/submit');
    expect(submit.request.body.signup.practical.numeric_ref).toBe('0042');
    submit.flush(
      { token: null, result: { ...result, errors: { practical: [{ type: 'digits_only', id: 'numeric_ref' }] } } },
      { status: 400, statusText: 'Bad Request' },
    );
    fixture.detectChanges();
    expect(query('.messages').textContent).toContain(message);
    click('.messages .error-link');
    const invalid = query<HTMLInputElement>('#preview-practical-0-5');
    expect(invalid.value).toBe('0042');
    expect(invalid.getAttribute('aria-invalid')).toBe('true');
    expect(query('.field-errors').textContent).toContain(message);
  });

  it.each([
    ['da', 'price_changed', 'Prisen har ændret sig'],
    ['da', 'signup_changed', 'Hent din tilmelding igen'],
    ['en', 'signup_changed', 'Load your existing signup again'],
  ])('does not resubmit a refused review in %s (%s)', (lang, error, message) => {
    init();
    fill('#preview-language', lang);
    prepareReview();
    http.expectOne('/api/signup/submit').flush({ token: 'old-review', result });
    fixture.detectChanges();
    click('.price-summary button');
    http.expectOne('/api/signup/confirm').flush(
      {
        result: { ...result, total: 450, errors: { confirm: [{ type: error }] } },
        info: null,
      },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();
    expect(query('.messages').textContent).toContain(message);
    expect(query('.messages').textContent).not.toContain('confirm:');
    expect(host.querySelector('.summary')).toBeNull();
    http.expectNone('/api/signup/submit');
    http.expectNone('/api/signup/confirm');
  });

  it('updates steps from current choices without losing answers when changing step or language', () => {
    init(true, false, true);
    expect(query('.step-kicker').textContent).toContain('Trin 1 af 4');
    expect(host.querySelectorAll('.page').length).toBe(1);
    expect(host.querySelector('#preview-junior-0-0')).toBeNull();
    fill('#preview-practical-0-1', 'Test');
    click('#preview-practical-0-4');
    click('input[value="Juniordeltager"]');
    fill('#preview-practical-1-0', 'ask');
    expect(query('.step-kicker').textContent).toContain('Trin 1 af 5');
    next();
    expect(query('#signup-step-title').textContent).toBe('Junior');
    expect(query('.step-kicker').textContent).toContain('Trin 2 af 5');
    fill('#preview-junior-0-0', 'Only synthetic');
    click('.step-actions .back');
    expect(query<HTMLInputElement>('#preview-practical-0-1').value).toBe('Test');
    fill('#preview-language', 'en');
    next();
    expect(query<HTMLInputElement>('#preview-junior-0-0').value).toBe('Only synthetic');
    expect(query('.step-kicker').textContent).toContain('Step 2 of 5');
    click('.step-actions .back');
    click('input[value="Deltager"]');
    expect(query('.step-kicker').textContent).toContain('Step 1 of 4');
    expect(host.querySelector('#preview-junior-0-0')).toBeNull();
  });

  it('never asks someone on the Junior waiting list to pay, even with extras and a queued confirmation', () => {
    init();
    prepareReview();
    const reserve = { ...result, juniorAdmission: 'reserve' };
    http.expectOne('/api/signup/submit').flush({ token: 'reserve-token', result: reserve });
    fixture.detectChanges();
    expect(host.querySelector('.price-summary')?.textContent).toContain('Du skal ikke betale nu');
    expect(host.querySelector('.price-summary')?.textContent).not.toContain('Restbeløb:');
    click('.price-summary button');
    http.expectOne('/api/signup/confirm').flush({
      result: reserve,
      info: { id: 99, password: '987654' },
      confirmationQueued: true,
      paymentLink: '/payment#token=unexpected',
    });
    fixture.detectChanges();
    expect(host.querySelector('#signup-confirmed')?.textContent).toContain('På venteliste');
    expect(host.querySelector('.summary')?.textContent).toContain('Du har ikke en endeligt bekræftet plads');
    expect(host.querySelector('.summary')?.textContent).not.toContain('Restbeløb:');
    expect(host.querySelector('.summary app-button a')).toBeNull();
  });

  it('only links to an internal payment capability from a successful confirmation', () => {
    init();
    prepareReview();
    http.expectOne('/api/signup/submit').flush({ token: 'preview-quote', result });
    fixture.detectChanges();
    click('.price-summary button');
    http.expectOne('/api/signup/confirm').flush({
      result,
      info: { id: 99, password: '987654' },
      paymentLink: '/payment#token=fictional-only',
      paymentSimulation: true,
    });
    fixture.detectChanges();
    expect(host.querySelector<HTMLAnchorElement>('.summary app-button a')?.getAttribute('href')).toBe(
      '/payment#token=fictional-only',
    );
    expect(host.querySelector<HTMLAnchorElement>('.summary details a')?.getAttribute('href')).toBe(
      '/payment#token=fictional-only',
    );
    expect(host.textContent).toContain('Ingen e-mail er afsendt');
    http.expectNone(req => req.url.startsWith('/api/public/payments/'));
  });

  it('returns from review to edit without confirming the prior token', () => {
    init();
    prepareReview();
    http.expectOne('/api/signup/submit').flush({ token: 'old-price', result });
    fixture.detectChanges();
    click('button[aria-label="Rediger Dine oplysninger"]');
    expect(host.querySelector('.price-summary')).toBeNull();
    fill('#preview-practical-0-1', 'Changed');
    expect(query<HTMLInputElement>('#preview-practical-0-1').value).toBe('Changed');
    http.expectNone('/api/signup/confirm');
    http.expectNone('/api/signup/submit');
  });

  it('allows a new late signup but prevents editing an existing registration after the ordinary deadline', () => {
    init(true, false, false, false, false, false, false, true);
    expect(host.textContent).toContain('Sen tilmelding:');
    expect(host.textContent).toContain('aktiviteter, mad og wear er lukket');
    fill('#preview-id', '99');
    fill('#preview-code', '987654');
    click('.load button');
    http.expectOne('/api/signup/load').flush({ id: 99, signup: { fornavn: 'Test' }, warnings: [], errors: [] });
    TestBed.tick();
    fixture.detectChanges();
    expect(host.textContent).toContain('Fristen for at ændre din tilmelding er overskredet.');
    expect(host.querySelector<HTMLFieldSetElement>('.step-fields')?.disabled).toBe(true);
    goTo(3);
    expect(host.querySelector<HTMLButtonElement>('.step-actions button[type="submit"]')?.disabled).toBe(true);
    http.expectNone('/api/signup/submit');
  });

  it('allows loading but disables review when signup is closed', () => {
    init(false);
    goTo(3);
    expect(host.querySelector<HTMLButtonElement>('.step-actions button[type="submit"]')?.disabled).toBe(true);
    expect(host.querySelector<HTMLButtonElement>('.load button')?.disabled).toBe(false);
    expect(host.textContent).toContain('Tilmeldingen er lukket');
  });
});
