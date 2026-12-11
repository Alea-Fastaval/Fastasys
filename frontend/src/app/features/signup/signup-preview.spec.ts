import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { SignupPreviewComponent } from './signup-preview';
import { canOpenSignupPreview } from './signup-preview-access';
import { signupPreviewRoutes } from './signup-preview.routes';

const status = {
  isSignupOpen: true,
  isJuniorSignupOpen: false,
  isLateSignup: false,
  conventionStart: '2027-03-24',
  conventionEnd: '2027-03-25',
};
const labels = (da: string, en: string) => ({ da, en });
const result = {
  errors: {},
  categories: { entry: [{ key: 'entry:partout', price: 400 }], activity: [{ key: 'activity:10', price: 30 }] },
  total: 430,
  paid: 0,
};

describe('internal participant signup preview', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<SignupPreviewComponent>;
  let host: HTMLElement;
  let routeData: { staffPreview?: boolean };

  beforeEach(() => {
    routeData = {};
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { data: routeData } },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function init(isSignupOpen = true, includeDigits = false): void {
    fixture = TestBed.createComponent(SignupPreviewComponent);
    host = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/signup/pages').flush([
      { key: 'activity', order: 20 },
      { key: 'practical', order: 10 },
      { key: 'entry', order: 15 },
      { key: 'together', order: 30 },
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
              options: [{ value: 'Deltager', text: labels('Deltager', 'Participant'), default: true }],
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
    http.expectOne('/api/signup/pages/entry').flush({
      title: labels('Indgang', 'Entry'),
      sections: [{ items: [{ infosys_id: 'entry:partout', type: 'checkbox', text: labels('Partout', 'All days') }] }],
    });
    http.expectOne('/api/signup/pages/activity').flush({
      title: labels('Aktiviteter', 'Activities'),
      sections: [
        { items: [{ infosys_id: 'activity_language:dansk', type: 'checkbox', text: labels('Dansk', 'Danish') }] },
        { module: 'activities' },
      ],
    });
    http
      .expectOne('/api/signup/pages/together')
      .flush({ title: labels('Helte', 'Heroes'), sections: [{ module: 'hero' }] });
    http.expectOne('/api/signup/status').flush({ ...status, isSignupOpen });
    http.expectOne('/api/signup/config/main').flush({});
    http
      .expectOne('/api/signup/config/hero')
      .flush({ times: [{ infosys_id: 'morning', text: labels('Morgen', 'Morning'), skip: 1 }] });
    http.expectOne('/api/signup/activities').flush({
      activities: [{ id: 1, title: labels('Scenarie', 'Scenario'), canSignUp: true }],
      runs: [
        { id: 10, activityId: 1, day: '2027-03-25', startsAt: '2027-03-25T10:00:00Z', endsAt: '2027-03-25T14:00:00Z' },
      ],
    });
    fixture.detectChanges();
  }

  function query<T extends HTMLElement>(selector: string): T {
    const node = host.querySelector<T>(selector);
    if (!node) throw new Error('Missing test control: ' + selector);
    return node;
  }

  function fill(selector: string, value: string): void {
    const node = query<HTMLInputElement | HTMLSelectElement>(selector);
    node.value = value;
    node.dispatchEvent(new Event(node instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
    fixture.detectChanges();
  }

  function click(selector: string): void {
    query<HTMLElement>(selector).click();
    fixture.detectChanges();
  }

  function prepareReview(): void {
    fill('#preview-practical-0-1', 'Test');
    fill('#preview-practical-0-2', '1990-05-01');
    fill('#preview-practical-0-3', 'test@example.invalid');
    click('#preview-practical-0-4');
    click('#preview-entry-0-0');
    click('#preview-activity-0-0');
    fill('#preview-activity-1-0', '1');
    click('#preview-together-0-0');
    const form = query<HTMLFormElement>('form:has(button.primary)');
    const invalid = [
      ...form.querySelectorAll<HTMLInputElement | HTMLSelectElement>('input:invalid, select:invalid'),
    ].map(node => node.id || node.name);
    expect(invalid).toEqual([]);
    click('button.primary[type=submit]');
  }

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
      { key: 'food', data: { title: labels('Mad', 'Food'), sections: [{ module: 'food' }] } },
    ]);
    http.expectOne('/api/signup/status').flush({ ...status, isSignupOpen: false, isLateSignup: false });
    http.expectOne('/api/signup/activities').flush({ activities: [], runs: [] });
    http.expectOne('/api/signup/config/hero').flush({});
    http.expectOne('/api/signup/config/main').flush({});
    fixture.detectChanges();

    expect(host.querySelector('h1')?.textContent).toContain('Forhåndsvisning af tilmelding');
    expect(host.textContent).toContain('Gemte oplysninger');
    expect(host.textContent).toContain('Dette modul kan endnu ikke forhåndsvises');
    expect(host.textContent).not.toContain('Tilmeldingen er lukket i denne database');
    expect(host.querySelector('#preview-code, button[type="submit"]')).toBeNull();
    expect(query<HTMLInputElement>('#preview-welcome-0-0').disabled).toBe(false);
    fill('#preview-welcome-0-0', 'Synthetic text');
    const event = new Event('submit', { bubbles: true, cancelable: true });
    query<HTMLFormElement>('form').dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);
    await new Promise(resolve => setTimeout(resolve, 350));
    http.expectNone(request => request.method !== 'GET' || request.url === '/api/signup/pages');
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
    expect([...host.querySelectorAll('.page h2')].map(node => node.textContent?.trim())).toEqual([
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
    expect(host.querySelector('.summary')?.textContent).toMatch(/DKK\s*430/);

    click('.summary button');
    const confirm = http.expectOne('/api/signup/confirm');
    expect(confirm.request.body).toEqual({ token: 'preview-quote' });
    expect(host.querySelector('.summary button')).toBeNull();
    confirm.flush({ result, info: { id: 99, password: '987654' } });
    fixture.detectChanges();
    expect(host.querySelector('.summary')?.textContent).toContain('Signup confirmed');
    expect(host.querySelector('.summary')?.textContent).toContain('987654');
    http.expectNone('/api/signup/confirm');

    click('.summary button');
    fill('#preview-id', '99');
    fill('#preview-code', '987654');
    click('.load button');
    const load = http.expectOne('/api/signup/load');
    expect(load.request.body).toEqual({ id: '99', password: '987654' });
    expect(host.querySelector<HTMLInputElement>('#preview-code')?.value).toBe('');
    load.flush({
      id: 99,
      signup: { fornavn: 'Test', 'activity:10': '1', gdpr_accept: 'on' },
      warnings: [],
      errors: [],
    });
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
    expect(host.textContent).toContain('Editing participant');
    expect(host.querySelector<HTMLInputElement>('#preview-practical-0-1')?.value).toBe('Test');
    expect(host.querySelector<HTMLInputElement>('#preview-practical-0-4')?.checked).toBe(false);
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
    expect(input.value).toBe('0042');
  });

  it('does not resubmit if the server refuses a changed price', () => {
    init();
    prepareReview();
    http.expectOne('/api/signup/submit').flush({ token: 'old-price', result });
    fixture.detectChanges();
    click('.summary button');
    http.expectOne('/api/signup/confirm').flush(
      {
        result: { ...result, total: 450, errors: { confirm: [{ type: 'price_changed' }] } },
        info: null,
      },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();
    expect(host.textContent).toContain('Prisen har ændret sig');
    expect(host.querySelector('.summary')).toBeNull();
    http.expectNone('/api/signup/submit');
    http.expectNone('/api/signup/confirm');
  });

  it('allows loading but disables review when signup is closed', () => {
    init(false);
    expect(host.querySelector<HTMLButtonElement>('.primary')?.disabled).toBe(true);
    expect(host.querySelector<HTMLButtonElement>('.load button')?.disabled).toBe(false);
    expect(host.textContent).toContain('Tilmeldingen er lukket');
  });
});
