import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, ParamMap, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { JsonObject, SignupFormPage, SignupFormPageSummary, UpdateSignupFormPage } from '@shared/types';
import { SignupPagesComponent } from './signup-pages';

const url = '/api/management/signup-form/pages';

const summaries: SignupFormPageSummary[] = [
  { key: 'welcome', order: 1, slug: { en: 'Welcome', da: 'Velkommen' }, title: null, revision: 0 },
  { key: 'practical', order: 2, slug: { en: 'Practical', da: 'Praktisk' }, title: null, revision: 3 },
];

const definition = (): JsonObject => ({
  slug: { en: 'Practical', da: 'Praktisk' },
  title: { en: 'Practical info', da: 'Praktisk info' },
  order: 2,
  sections: [
    {
      headline: { en: 'Contact', da: 'Kontakt' },
      items: [
        { type: 'email', text: { en: 'Email', da: 'E-mail' }, infosys_id: 'email', required: true },
        {
          type: 'select',
          text: { en: 'Size', da: 'Størrelse' },
          infosys_id: 'size',
          required_if: { type: 'checkbox', input: 'wear' },
          options: [{ value: 'S', text: { en: 'Small', da: 'Lille' } }],
        },
      ],
    },
    { module: 'food' },
  ],
});

const practical = (revision = 3): SignupFormPage => ({ key: 'practical', revision, definition: definition() });

describe('SignupPagesComponent', () => {
  let http: HttpTestingController;
  let params: BehaviorSubject<ParamMap>;

  beforeEach(async () => {
    params = new BehaviorSubject(convertToParamMap({ key: 'practical' }));
    await TestBed.configureTestingModule({
      imports: [SignupPagesComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { paramMap: params.asObservable(), snapshot: {} } },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  const render = (page: SignupFormPage | null = practical()) => {
    const fixture = TestBed.createComponent(SignupPagesComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    http.expectOne(url).flush(summaries);
    if (page) http.expectOne(`${url}/practical`).flush(page);
    fixture.detectChanges();
    return fixture;
  };

  const element = (fixture: ReturnType<typeof render>) => fixture.nativeElement as HTMLElement;

  const input = (fixture: ReturnType<typeof render>, selector: string) => {
    const field = element(fixture).querySelector<HTMLInputElement | HTMLTextAreaElement>(selector);
    if (!field) throw new Error(`No field ${selector}`);
    return field;
  };

  const type = (fixture: ReturnType<typeof render>, field: HTMLInputElement | HTMLTextAreaElement, value: string) => {
    field.value = value;
    field.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };

  const key = (field: HTMLElement, key: string, init: KeyboardEventInit = {}) =>
    field.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...init }));

  const expectPut = (revision = 3) => {
    const request = http.expectOne(`${url}/practical`);
    expect(request.request.method).toBe('PUT');
    const body = request.request.body as UpdateSignupFormPage;
    expect(body.revision).toBe(revision);
    return { request, body, sections: body.definition['sections'] as JsonObject[] };
  };

  const sectionItems = (sections: JsonObject[], index = 0) => sections[index]['items'] as JsonObject[];

  const loaded = (component: SignupPagesComponent) => {
    const current = component.current();
    if (!current) throw new Error('No page loaded');
    return current;
  };

  const firstItems = (component: SignupPagesComponent) => loaded(component).page.sections[0].items ?? [];

  it("shows the pages and the page in Infosys's layout", async () => {
    const fixture = render();
    await fixture.whenStable();
    fixture.detectChanges();
    const page = element(fixture);

    expect(
      Array.from(page.querySelectorAll('.nav-page')).map(nav => nav.textContent?.replace(/\s+/g, ' ').trim()),
    ).toEqual(['Welcome Velkommen', 'Practical Praktisk']);
    expect(page.querySelector('.nav-page.selected')?.textContent).toContain('Praktisk');
    expect(
      Array.from(page.querySelectorAll('legend')).map(legend => legend.textContent?.replace(/\s+/g, ' ').trim()),
    ).toEqual([
      'Page : practical',
      'Section : 0',
      'email : email signupPages.required signupPages.disabled',
      'select : size',
      'option : S',
      'Module : food',
    ]);
    expect(page.querySelector<HTMLInputElement>('.signup-page > .field-title-da input')?.value).toBe('Praktisk info');
    expect(page.querySelector<HTMLInputElement>('.field-module input')?.value).toBe('food');
    // The email is required; a select has no ticks in Infosys
    expect(page.querySelector<HTMLInputElement>('.tick.required input')?.checked).toBe(true);
    expect(page.querySelectorAll('.tick')).toHaveLength(2);
  });

  it('shows "Kan være påkrævet" when a rule decides it', () => {
    const changed = practical();
    const items = sectionItems(changed.definition['sections'] as JsonObject[]);
    items[0]['required_if'] = { type: 'checkbox', input: 'other' };
    const fixture = render(changed);

    expect(element(fixture).querySelector('.may-be-required')?.textContent?.trim()).toBe('signupPages.mayBeRequired');
    expect(element(fixture).querySelector('.tick.required')).toBeNull();
  });

  it('shows one language at a time when asked', () => {
    const fixture = render();
    fixture.componentInstance.language.set('da');
    fixture.detectChanges();

    expect(element(fixture).querySelector('.field-title-en')).toBeNull();
    expect(element(fixture).querySelector('.field-title-da')).not.toBeNull();
    expect(element(fixture).querySelector('.nav-page')?.textContent?.trim()).toBe('Velkommen');
  });

  it('saves a changed text trimmed with the whole page, and keeps other unsaved texts', () => {
    const fixture = render();
    const title = input(fixture, '.signup-page > .field-title-da input');
    const headline = input(fixture, '.field-headline-en input');
    expect(element(fixture).querySelector('.text-submit')).toBeNull();

    type(fixture, headline, 'Contact us');
    type(fixture, title, '  Praktisk  ');
    expect(element(fixture).querySelectorAll('.text-submit')).toHaveLength(2);

    key(title, 'Enter');
    const { request, body, sections } = expectPut();
    expect(body.definition['title']).toEqual({ en: 'Practical info', da: 'Praktisk' });
    expect(sections[0]['headline']).toEqual({ en: 'Contact', da: 'Kontakt' });
    expect(sectionItems(sections)[0]).toEqual({
      type: 'email',
      text: { en: 'Email', da: 'E-mail' },
      infosys_id: 'email',
      required: true,
    });
    request.flush(practical(4));
    fixture.detectChanges();

    expect(title.value).toBe('Praktisk');
    expect(fixture.componentInstance.current()?.revision).toBe(4);
    // The headline is still changed, and is saved from the new revision
    expect(headline.value).toBe('Contact us');
    expect(element(fixture).querySelectorAll('.text-submit')).toHaveLength(1);
    (element(fixture).querySelector('.field-headline-en app-button.text-submit button') as HTMLButtonElement).click();
    const second = expectPut(4);
    expect(second.sections[0]['headline']).toEqual({ en: 'Contact us', da: 'Kontakt' });
    second.request.flush(practical(5));
  });

  it('saves a text area with Ctrl+Enter or Ctrl+S, not Enter, and Esc undoes the change', () => {
    const fixture = render();
    const text = input(fixture, '.signup-page-item[data-type="email"] > .field-text-da textarea');

    type(fixture, text, 'Din e-mail');
    key(text, 'Enter');
    http.expectNone(`${url}/practical`);

    key(text, 'Escape');
    fixture.detectChanges();
    expect(text.value).toBe('E-mail');
    expect(element(fixture).querySelector('.text-submit')).toBeNull();

    type(fixture, text, 'Din e-mail');
    key(text, 's', { ctrlKey: true });
    const put = expectPut();
    expect(sectionItems(put.sections)[0]['text']).toEqual({ en: 'Email', da: 'Din e-mail' });
    put.request.flush(practical(4));
  });

  it('saves a tick at once, one change at a time', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const emailUid = firstItems(component)[0].uid;

    component.updateFlag(emailUid, 'required', false);
    const put = expectPut();
    expect(sectionItems(put.sections)[0]).not.toHaveProperty('required');
    // Shown at once …
    expect(firstItems(component)[0].required).toBe(false);

    component.updateFlag(emailUid, 'disabled', true);
    // … and only one change at a time
    http.expectNone(`${url}/practical`);
    put.request.flush(practical(4));
    expect(loaded(component).revision).toBe(4);
  });

  it('takes a tick back when saving fails', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const emailUid = firstItems(component)[0].uid;

    component.updateFlag(emailUid, 'disabled', true);
    const put = expectPut();
    expect(sectionItems(put.sections)[0]['disabled']).toBe(true);
    put.request.flush({}, { status: 500, statusText: 'Server error' });

    expect(firstItems(component)[0].disabled).toBe(false);
    expect(component.saveError()).toBe('signupPages.communicationError');
  });

  it("adds elements where Infosys's editor did, also options to a select", () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const page = () => loaded(component).page;

    // Nothing selected: a section goes last, and items and options can't be added
    component.addSection();
    let put = expectPut();
    expect(put.sections.map(section => section['headline'] ?? section['module'])).toEqual([
      { en: 'Contact', da: 'Kontakt' },
      'food',
      { en: 'New Section', da: 'Ny Sektion' },
    ]);
    put.request.flush(practical(4));
    component.addItem('email');
    component.addOption();
    http.expectNone(`${url}/practical`);

    // The section selected: a new item goes first in it
    component.selected.set(page().sections[0].uid);
    component.addItem('checkbox');
    put = expectPut(4);
    expect(sectionItems(put.sections)[0]).toEqual({
      type: 'checkbox',
      text: { en: 'New Item', da: 'Nyt Element' },
      infosys_id: 'unknown',
    });
    put.request.flush(practical(5));

    // An option of the select selected: a new option goes after it (Infosys's typo left select out)
    const select = firstItems(component)[2];
    component.selected.set((select.options ?? [])[0].uid);
    expect(component.canAddOption()).toBe(true);
    component.addOption();
    put = expectPut(5);
    expect(sectionItems(put.sections)[2]['options']).toEqual([
      { value: 'S', text: { en: 'Small', da: 'Lille' } },
      { value: 'unknown', text: { en: 'New Option', da: 'Ny Mulighed' } },
    ]);
    put.request.flush(practical(6));

    // A paragraph gets no infosys_id and goes after the selected item
    component.selected.set(firstItems(component)[0].uid);
    component.addItem('paragraph');
    put = expectPut(6);
    expect(sectionItems(put.sections)[1]).toEqual({ type: 'paragraph', text: { en: 'New Item', da: 'Nyt Element' } });
    put.request.flush(practical(7));
  });

  it('moves and deletes the selected element', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const [email, select] = firstItems(component);

    expect(component.canMove(1)).toBe(false);
    component.selected.set(email.uid);
    expect(component.canMove(-1)).toBe(false);
    expect(component.canMove(1)).toBe(true);
    component.move(1);
    let put = expectPut();
    expect(sectionItems(put.sections).map(item => item['infosys_id'])).toEqual(['size', 'email']);
    put.request.flush(practical(4));
    expect(firstItems(component).map(item => item.uid)).toEqual([select.uid, email.uid]);

    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    component.remove();
    expect(confirm).toHaveBeenCalledWith('signupPages.confirmDelete');
    http.expectNone(`${url}/practical`);

    confirm.mockReturnValue(true);
    component.remove();
    put = expectPut(4);
    expect(sectionItems(put.sections).map(item => item['infosys_id'])).toEqual(['size']);
    put.request.flush(practical(5));
    expect(component.selected()).toBeNull();
  });

  it('checks Avanceret before sending it, and shows what the server refuses', () => {
    const fixture = render();
    const advanced = input(fixture, '.signup-page-item[data-type="select"] > .advanced textarea');
    expect(JSON.parse(advanced.value)).toEqual({ required_if: { type: 'checkbox', input: 'wear' } });

    type(fixture, advanced, '{"required_if": ');
    key(advanced, 'Enter', { ctrlKey: true });
    fixture.detectChanges();
    http.expectNone(`${url}/practical`);
    expect(element(fixture).querySelector('.advanced-error')?.textContent?.trim()).toBe(
      'signupPages.advancedErrors.invalidJson',
    );

    type(fixture, advanced, '{"options": []}');
    key(advanced, 's', { ctrlKey: true });
    fixture.detectChanges();
    expect(element(fixture).querySelector('.advanced-error')?.textContent?.trim()).toBe(
      'signupPages.advancedErrors.reserved',
    );

    type(fixture, advanced, '{"maxlength": 0}');
    key(advanced, 's', { ctrlKey: true });
    const put = expectPut();
    expect(sectionItems(put.sections)[1]).toMatchObject({ infosys_id: 'size', maxlength: 0 });
    expect(sectionItems(put.sections)[1]).not.toHaveProperty('required_if');
    put.request.flush(
      { message: 'sections[0].items[1].maxlength: must be a whole number above 0' },
      { status: 400, statusText: 'Bad request' },
    );
    fixture.detectChanges();

    expect(element(fixture).querySelector('.save-error')?.textContent?.trim()).toBe('signupPages.refused');
    // The change is kept so it can be corrected
    expect(advanced.value).toBe('{"maxlength": 0}');
  });

  it('refuses to overwrite a page someone else saved, and reloads it on request', () => {
    const fixture = render();
    const title = input(fixture, '.signup-page > .field-title-en input');
    type(fixture, title, 'Practical stuff');
    key(title, 'Enter');
    expectPut().request.flush({ message: 'changed' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();

    expect(element(fixture).querySelector('.conflict')).not.toBeNull();
    (element(fixture).querySelector('app-button.reload button') as HTMLButtonElement).click();
    http.expectOne(`${url}/practical`).flush(practical(9));
    fixture.detectChanges();

    expect(element(fixture).querySelector('.conflict')).toBeNull();
    expect(fixture.componentInstance.current()?.revision).toBe(9);
    expect(input(fixture, '.signup-page > .field-title-en input').value).toBe('Practical info');
  });

  it('wraps the selected text in [b]…[/b]', () => {
    const fixture = render();
    const text = input(fixture, '.signup-page-item[data-type="email"] > .field-text-en textarea');
    text.focus();
    text.setSelectionRange(0, 5);

    key(document.body, 'b', { ctrlKey: true });
    fixture.detectChanges();

    expect(text.value).toBe('[b]Email[/b]');
    expect(fixture.componentInstance.isChanged(firstItems(fixture.componentInstance)[0].uid, 'text.en')).toBe(true);
  });

  it('keeps each page while switching, and says when a page is unknown', () => {
    const fixture = render();
    const title = input(fixture, '.signup-page > .field-title-en input');
    type(fixture, title, 'Changed');

    params.next(convertToParamMap({ key: 'welcome' }));
    http
      .expectOne(`${url}/welcome`)
      .flush({ key: 'welcome', revision: 0, definition: { ...definition(), sections: [] } } satisfies SignupFormPage);
    fixture.detectChanges();
    expect(element(fixture).querySelector('legend')?.textContent).toContain('Page : welcome');

    // Back again: not fetched again, and the unsaved title is still there
    params.next(convertToParamMap({ key: 'practical' }));
    fixture.detectChanges();
    expect(input(fixture, '.signup-page > .field-title-en input').value).toBe('Changed');

    params.next(convertToParamMap({ key: 'nothing' }));
    http.expectOne(`${url}/nothing`).flush({}, { status: 404, statusText: 'Not found' });
    fixture.detectChanges();
    expect(element(fixture).querySelector('.load-error')?.textContent?.trim()).toBe('signupPages.unknownPage');
  });

  it('asks for a page when none is chosen, and shows an access error', () => {
    params.next(convertToParamMap({}));
    const fixture = render(null);
    expect(element(fixture).querySelector('.choose-page')).not.toBeNull();

    const forbidden = TestBed.createComponent(SignupPagesComponent);
    forbidden.detectChanges();
    http.expectOne(url).flush({}, { status: 403, statusText: 'Forbidden' });
    forbidden.detectChanges();
    expect((forbidden.nativeElement as HTMLElement).querySelector('.load-error')?.textContent?.trim()).toBe(
      'signupPages.forbidden',
    );
  });
});
