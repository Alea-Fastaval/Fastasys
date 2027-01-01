import { CdkDropList } from '@angular/cdk/drag-drop';
import { By } from '@angular/platform-browser';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, ParamMap, convertToParamMap, provideRouter, Router } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { Mock, afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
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
  let scrollIntoView: Mock<(arg?: boolean | ScrollIntoViewOptions) => void>;

  beforeEach(() => {
    // jsdom has no scrolling
    scrollIntoView = vi.fn<(arg?: boolean | ScrollIntoViewOptions) => void>();
    Element.prototype.scrollIntoView = scrollIntoView;
    params = new BehaviorSubject(convertToParamMap({ key: 'practical' }));
    TestBed.configureTestingModule({
      imports: [SignupPagesComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { paramMap: params.asObservable(), snapshot: {} } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  const render = (page: SignupFormPage | null = practical(), pageSummaries = summaries) => {
    const fixture = TestBed.createComponent(SignupPagesComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    http.expectOne(url).flush(pageSummaries);
    if (page) http.expectOne(`${url}/${page.key}`).flush(page);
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
    field.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
  };

  const key = (field: HTMLElement, key: string, init: KeyboardEventInit = {}) =>
    field.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...init }));

  const view = (fixture: ReturnType<typeof render>, mode: 'da' | 'en' | 'both') => {
    const selector = mode === 'both' ? '.compare-languages' : '.locale-' + mode;
    (element(fixture).querySelector(selector + ' button') as HTMLButtonElement).click();
    fixture.detectChanges();
  };

  it.each([
    ['activity', 'activities'],
    ['food', 'food'],
    ['wear', 'wear'],
  ])('adds the live %s catalogue to the saved page without replacing its text', (key, module) => {
    const page: SignupFormPage = {
      key,
      revision: 7,
      definition: {
        ...definition(),
        sections: [{ items: [{ type: 'paragraph', text: { da: 'Bevar denne tekst', en: 'Keep this text' } }] }],
      },
    };
    params.next(convertToParamMap({ key }));
    const fixture = render(page, [{ key, order: 2, slug: null, title: null, revision: 7, modules: [] }]);
    const add = element(fixture).querySelector<HTMLButtonElement>('.add-catalogue-module button');
    expect(add).not.toBeNull();
    add?.click();
    const update = http.expectOne(`${url}/${key}`);
    expect(update.request.method).toBe('PUT');
    expect(update.request.body).toEqual({
      revision: 7,
      definition: { ...page.definition, sections: [...(page.definition['sections'] as JsonObject[]), { module }] },
    });
    update.flush({ key, revision: 8, definition: update.request.body.definition });
    fixture.detectChanges();
    expect(element(fixture).querySelector('.add-catalogue-module')).toBeNull();
    expect(fixture.componentInstance.current()?.page.sections.map(section => section.module)).toEqual([null, module]);
    fixture.componentInstance.addCatalogueModule();
    http.expectNone(`${url}/${key}`);
  });

  it('adds the opt-in Hero Force module with a bilingual heading without changing existing fields', () => {
    const key = 'together';
    const page: SignupFormPage = {
      key,
      revision: 7,
      definition: {
        ...definition(),
        sections: [{ items: [{ type: 'checkbox', infosys_id: 'together:hero', text: { da: 'Helte', en: 'Heroes' } }] }],
      },
    };
    params.next(convertToParamMap({ key }));
    const fixture = render(page, [{ key, order: 7, slug: null, title: null, revision: 7, modules: [] }]);
    const add = element(fixture).querySelector<HTMLButtonElement>('.add-catalogue-module button');
    expect(add?.textContent).toContain('nav.heroForceMenu');
    add?.click();
    const update = http.expectOne(`${url}/${key}`);
    const sections = update.request.body.definition.sections;
    expect(sections[0]).toEqual((page.definition['sections'] as JsonObject[])[0]);
    expect(sections[1]).toEqual({
      headline: { da: 'Heltestyrken', en: 'The Hero Force' },
      module: 'hero',
      display_logic: [
        { type: 'default', status: 'hidden' },
        { type: 'checkbox', status: 'normal', input: 'together:hero' },
      ],
    });
    update.flush({ key, revision: 8, definition: update.request.body.definition });
    fixture.detectChanges();
    expect(element(fixture).querySelector('.add-catalogue-module')).toBeNull();
    expect(fixture.componentInstance.current()?.page.sections[1].headline).toEqual({
      da: 'Heltestyrken',
      en: 'The Hero Force',
    });
    fixture.componentInstance.addCatalogueModule();
    http.expectNone(`${url}/${key}`);
  });

  it('does not append a second catalogue module when already present on another saved page', () => {
    params.next(convertToParamMap({ key: 'food' }));
    const page: SignupFormPage = { key: 'food', revision: 1, definition: { ...definition(), sections: [] } };
    const fixture = render(page, [
      { key: 'food', order: 2, slug: null, title: null, revision: 1, modules: [] },
      { key: 'other', order: 3, slug: null, title: null, revision: 1, modules: ['food'] },
    ]);
    expect(element(fixture).querySelector('.add-catalogue-module')).toBeNull();
    expect(element(fixture).textContent).toContain('signupPages.catalogueModuleElsewhere');
    fixture.componentInstance.addCatalogueModule();
    http.expectNone(`${url}/food`);
  });

  it('creates a page with a permanent key and both languages, then navigates to it', () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = render();
    element(fixture).querySelector<HTMLButtonElement>('.create-page button')?.click();
    fixture.detectChanges();
    for (const [field, value] of Object.entries({
      key: 'travel-info',
      'title-da': 'Rejseinfo',
      'title-en': 'Travel information',
      'slug-da': 'Rejse',
      'slug-en': 'Travel',
    })) {
      type(fixture, input(fixture, '#new-signup-page-' + field), value);
    }
    element(fixture).querySelector<HTMLFormElement>('form.page-structure')?.dispatchEvent(new Event('submit'));
    const request = http.expectOne(url);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      key: 'travel-info',
      title: { da: 'Rejseinfo', en: 'Travel information' },
      slug: { da: 'Rejse', en: 'Travel' },
    });
    request.flush({ key: 'travel-info', revision: 0, definition: { ...request.request.body, order: 3, sections: [] } });
    fixture.detectChanges();
    expect(navigate).toHaveBeenCalledWith(['/management/signup-pages', 'travel-info']);
    expect(fixture.componentInstance.pages().map(page => page.key)).toEqual(['welcome', 'practical', 'travel-info']);
  });

  it('saves an explicit reorder with revisions and updates the cached page without discarding its drafts', () => {
    const fixture = render();
    const ui = element(fixture);
    const component = fixture.componentInstance;
    view(fixture, 'en');
    type(fixture, input(fixture, '#signup-page-title-en'), 'Unsaved title');
    ui.querySelector<HTMLButtonElement>('.edit-page-order button')?.click();
    fixture.detectChanges();
    ui.querySelectorAll<HTMLButtonElement>('.page-up button')[1].click();
    fixture.detectChanges();
    expect(component.pages().map(page => page.key)).toEqual(['welcome', 'practical']);
    ui.querySelector<HTMLButtonElement>('.save-page-order button')?.click();
    const request = http.expectOne('/api/management/signup-form/page-order');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({
      pages: [
        { key: 'practical', revision: 3 },
        { key: 'welcome', revision: 0 },
      ],
    });
    request.flush([
      { ...summaries[1], order: 1, revision: 4 },
      { ...summaries[0], order: 2, revision: 1 },
    ]);
    fixture.detectChanges();
    expect(component.pages().map(page => page.key)).toEqual(['practical', 'welcome']);
    expect(component.current()?.revision).toBe(4);
    expect(component.current()?.page.order).toBe(1);
    expect(input(fixture, '#signup-page-title-en').value).toBe('Unsaved title');
  });

  const expectPut = (revision = 3) => {
    const request = http.expectOne(`${url}/practical`);
    expect(request.request.method).toBe('PUT');
    const body = request.request.body as UpdateSignupFormPage;
    expect(body.revision).toBe(revision);
    return { request, body, sections: body.definition['sections'] as JsonObject[] };
  };

  const sectionItems = (sections: JsonObject[], index = 0) => sections[index]['items'] as JsonObject[];

  it('adds from the drag palette at the drop index and moves a question with its rules intact', () => {
    const fixture = render();
    let lists = fixture.debugElement.queryAll(By.directive(CdkDropList));
    const section = lists[1].injector.get(CdkDropList);
    lists[1].triggerEventHandler('cdkDropListDropped', {
      item: { data: { type: 'radio' } },
      container: section,
      previousContainer: lists[0].injector.get(CdkDropList),
      currentIndex: 1,
      isPointerOverContainer: true,
    });
    let { request, body, sections } = expectPut();
    expect(sectionItems(sections).map(item => item['type'])).toEqual(['email', 'radio', 'select']);
    request.flush({ key: 'practical', revision: 4, definition: body.definition });
    fixture.detectChanges();

    lists = fixture.debugElement.queryAll(By.directive(CdkDropList));
    const updated = lists[1].injector.get(CdkDropList);
    const item = fixture.componentInstance.current()?.page.sections[0].items?.[2];
    lists[1].triggerEventHandler('cdkDropListDropped', {
      item: { data: { uid: item?.uid } },
      container: updated,
      previousContainer: updated,
      previousIndex: 2,
      currentIndex: 0,
      isPointerOverContainer: true,
    });
    ({ request, body, sections } = expectPut(4));
    expect(sectionItems(sections).map(item => item['type'])).toEqual(['select', 'email', 'radio']);
    expect(sectionItems(sections)[0]['required_if']).toEqual({ type: 'checkbox', input: 'wear' });
    expect(sectionItems(sections)[0]['options']).toEqual([{ value: 'S', text: { en: 'Small', da: 'Lille' } }]);
    request.flush({ key: 'practical', revision: 5, definition: body.definition });
  });

  it('toggles digits-only on a text field without changing its other rules and rolls back a failed save', async () => {
    const page = practical();
    const [section] = page.definition['sections'] as JsonObject[];
    const [item] = section['items'] as JsonObject[];
    item['type'] = 'text_input';
    item['maxlength'] = 7;

    const fixture = render(page);
    const checkbox = input(fixture, '.digits-only input') as HTMLInputElement;
    checkbox.click();
    fixture.detectChanges();
    const { request, sections } = expectPut();
    expect(sectionItems(sections)[0]).toMatchObject({ type: 'text_input', maxlength: 7, digits_only: true });
    request.flush({}, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(checkbox.checked).toBe(false);
  });

  const loaded = (component: SignupPagesComponent) => {
    const current = component.current();
    if (!current) throw new Error('No page loaded');
    return current;
  };

  const firstItems = (component: SignupPagesComponent) => loaded(component).page.sections[0].items ?? [];

  // An element's own buttons (Tilføj, Flyt op, Flyt ned, Slet)
  const actions = (fixture: ReturnType<typeof render>, uid: string) => {
    const row = element(fixture).querySelector<HTMLElement>(`[data-uid="${uid}"] > .element-actions`);
    if (!row) throw new Error(`No buttons for ${uid}`);
    return row;
  };

  const button = (row: HTMLElement, name: string) => {
    const found = row.querySelector<HTMLButtonElement>(`app-button.${name} button`);
    if (!found) throw new Error(`No ${name} button`);
    return found;
  };

  const buttonNames = (row: HTMLElement) =>
    Array.from(row.querySelectorAll('app-button')).map(entry => entry.className.split(' ')[0]);

  const openMenu = (fixture: ReturnType<typeof render>, uid: string) => {
    button(actions(fixture, uid), 'add').click();
    fixture.detectChanges();
    const menu = document.querySelector<HTMLElement>('.add-menu');
    if (!menu) throw new Error('The menu did not open');
    return menu;
  };

  const menuEntries = (menu: HTMLElement) =>
    Array.from(menu.querySelectorAll('button')).map(
      entry => Array.from(entry.classList).find(name => name.startsWith('add-') && name !== 'add-item') ?? '',
    );

  const menuEntry = (menu: HTMLElement, name: string) => {
    const found = menu.querySelector<HTMLButtonElement>(`.${name}`);
    if (!found) throw new Error(`No ${name} in the menu`);
    return found;
  };

  const itemTypes = [
    'paragraph',
    'text_input',
    'text_area',
    'checkbox',
    'date',
    'telephone',
    'email',
    'radio',
    'select',
    'list',
  ];

  it('shows numbered pages, human-readable sections, and the Danish editor without duplicated fields', async () => {
    const fixture = render();
    await fixture.whenStable();
    fixture.detectChanges();
    const page = element(fixture);

    expect(Array.from(page.querySelectorAll('.page-number')).map(node => node.textContent?.trim())).toEqual(['1', '2']);
    expect(page.querySelector('.nav-page[aria-current="page"]')?.textContent).toContain('Praktisk');
    expect(page.querySelector('.page-header h2')?.textContent?.trim()).toBe('Praktisk info');
    expect(page.querySelector('.signup-page-section legend')?.textContent).toContain('Kontakt');
    expect(page.querySelector('.question-label')?.textContent?.trim()).toBe('E-mail');
    expect(page.querySelector<HTMLInputElement>('.field-title-da input')?.value).toBe('Praktisk info');
    expect(page.querySelector('.field-title-en')).toBeNull();
    expect(page.querySelector<HTMLInputElement>('.field-module input')?.value).toBe('food');
    expect(page.querySelector<HTMLInputElement>('.tick.required input')?.checked).toBe(true);
    expect(page.querySelectorAll('.tick')).toHaveLength(2);
    expect(page.querySelector('.field-settings')?.hasAttribute('open')).toBe(false);
    expect(page.querySelector('.open-preview a')?.getAttribute('href')).toBe('/management/signup-preview');
    expect(page.querySelector('.open-preview a')?.getAttribute('target')).toBe('_blank');
  });

  it('shows "Kan være påkrævet" when a rule decides it', () => {
    const changed = practical();
    const items = sectionItems(changed.definition['sections'] as JsonObject[]);
    items[0]['required_if'] = { type: 'checkbox', input: 'other' };
    const fixture = render(changed);

    expect(element(fixture).querySelector('.may-be-required')?.textContent?.trim()).toBe('signupPages.mayBeRequired');
    expect(element(fixture).querySelector('.tick.required')).toBeNull();
  });

  it('keeps unsaved text across language views and compares only when asked', () => {
    const fixture = render();
    type(fixture, input(fixture, '#signup-page-title-da'), 'Dansk kladde');
    view(fixture, 'en');
    expect(element(fixture).querySelector('.field-title-da')).toBeNull();
    type(fixture, input(fixture, '#signup-page-title-en'), 'English draft');
    view(fixture, 'both');
    expect(input(fixture, '#signup-page-title-da').value).toBe('Dansk kladde');
    expect(input(fixture, '#signup-page-title-en').value).toBe('English draft');
    expect(element(fixture).querySelector('.comparison')).not.toBeNull();
    view(fixture, 'da');
    expect(element(fixture).querySelector('.field-title-en')).toBeNull();
    expect(input(fixture, '#signup-page-title-da').value).toBe('Dansk kladde');
    http.expectNone(`${url}/practical`);
  });

  it('lists missing text and moves focus to the requested language and field', () => {
    const seed = practical();
    const email = sectionItems(seed.definition['sections'] as JsonObject[])[0];
    email['text'] = { da: 'Kontaktmail', en: '' };
    const fixture = render(seed);

    expect(element(fixture).querySelector('.page-translation-status')?.textContent).toContain(
      'signupPages.missingCount',
    );
    view(fixture, 'both');
    expect(element(fixture).querySelector('.translation-source')?.textContent).toContain('Kontaktmail');
    expect(element(fixture).querySelector('.field-text-en .missing-field')).not.toBeNull();
    (element(fixture).querySelector('.translation-checklist button') as HTMLButtonElement).click();
    fixture.detectChanges();
    const target = input(fixture, '.signup-page-item[data-type="email"] .field-text-en textarea');
    expect(document.activeElement).toBe(target);
    expect(fixture.componentInstance.language()).toBe('en');
    type(fixture, target, 'Email address');
    expect(fixture.componentInstance.missingTranslations()).toHaveLength(0);
    expect(fixture.componentInstance.draftCount()).toBe(1);
    http.expectNone(`${url}/practical`);
  });

  it('saves both language drafts explicitly with one revision and keeps edits made while saving', () => {
    const fixture = render();
    type(fixture, input(fixture, '#signup-page-title-da'), 'Dansk kladde');
    view(fixture, 'en');
    const english = input(fixture, '#signup-page-title-en');
    type(fixture, english, 'English draft');
    const save = () => (element(fixture).querySelector('.save-drafts button') as HTMLButtonElement).click();
    save();
    const failed = expectPut();
    failed.request.flush({}, { status: 500, statusText: 'Server error' });
    fixture.detectChanges();
    expect(english.value).toBe('English draft');
    expect(element(fixture).querySelector('.save-drafts')?.textContent).toContain('signupPages.retrySave');

    save();
    const { request, body } = expectPut();
    expect(body.definition['title']).toEqual({ da: 'Dansk kladde', en: 'English draft' });
    type(fixture, english, 'Later English edit');
    request.flush({ key: 'practical', revision: 4, definition: body.definition });
    fixture.detectChanges();
    expect(english.value).toBe('Later English edit');
    expect(fixture.componentInstance.draftCount()).toBe(1);
    expect(loaded(fixture.componentInstance).revision).toBe(4);
  });

  it('saves a changed text trimmed with the whole page, and keeps other unsaved texts', () => {
    const fixture = render();
    view(fixture, 'both');
    const title = input(fixture, '.signup-page .field-title-da input');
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
    const text = input(fixture, '.signup-page-item[data-type="email"] .field-text-da textarea');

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

  it('gives every element its own buttons under its texts', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const [contact, food] = loaded(component).page.sections;
    const [email, select] = firstItems(component);
    const option = (select.options ?? [])[0];

    // The page can only get a section, as in the previous system's menu
    expect(buttonNames(actions(fixture, 'page'))).toEqual(['add-section']);
    for (const uid of [contact.uid, food.uid, email.uid, select.uid, option.uid]) {
      expect(buttonNames(actions(fixture, uid))).toEqual(['add', 'move-up', 'move-down', 'delete']);
    }
    // Nothing to move past the ends of its own list
    expect(button(actions(fixture, contact.uid), 'move-up').disabled).toBe(true);
    expect(button(actions(fixture, contact.uid), 'move-down').disabled).toBe(false);
    expect(button(actions(fixture, food.uid), 'move-down').disabled).toBe(true);
    expect(button(actions(fixture, email.uid), 'move-up').disabled).toBe(true);
    expect(button(actions(fixture, select.uid), 'move-down').disabled).toBe(true);
    expect(button(actions(fixture, option.uid), 'move-up').disabled).toBe(true);
    expect(button(actions(fixture, option.uid), 'move-down').disabled).toBe(true);
  });

  it("adds from a section's own menu first in the section, and shows the new element", () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const contact = loaded(component).page.sections[0];

    // The menu the previous system showed with a section selected: no option
    const menu = openMenu(fixture, contact.uid);
    expect(menuEntries(menu)).toEqual(['add-section', ...itemTypes.map(type => `add-${type}`)]);

    menuEntry(menu, 'add-checkbox').click();
    const put = expectPut();
    expect(sectionItems(put.sections)[0]).toEqual({
      type: 'checkbox',
      text: { en: 'New Item', da: 'Nyt Element' },
      infosys_id: 'unknown',
    });
    put.request.flush(practical(4));
    fixture.detectChanges();

    // Scrolled into view, with its first text ready for typing
    const added = firstItems(component)[0];
    expect(added.type).toBe('checkbox');
    const fieldset = element(fixture).querySelector(`[data-uid="${added.uid}"]`);
    expect(scrollIntoView.mock.contexts).toContain(fieldset);
    expect(document.activeElement?.id).toBe(`signup-${added.uid}-text-da`);
  });

  it('creates a dropdown as an actual input rather than a static list', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const contact = loaded(component).page.sections[0];
    const menu = openMenu(fixture, contact.uid);
    menuEntry(menu, 'add-select').click();
    const put = expectPut();
    expect(sectionItems(put.sections)[0]).toEqual({
      type: 'select',
      text: { en: 'New Item', da: 'Nyt Element' },
      infosys_id: 'unknown',
    });
    put.request.flush(practical(4));
    fixture.detectChanges();
    const added = firstItems(component)[0];
    expect(added.type).toBe('select');
    expect(component.canAddOption(added.uid)).toBe(true);
    expect(element(fixture).querySelector('.signup-page-item[data-type="select"]')).not.toBeNull();
  });

  it('offers options on radio and select items, also from an option', () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const select = firstItems(component)[1];

    // The previous system's typo ('tiem:select') left select out; fixed
    const menu = openMenu(fixture, select.uid);
    expect(menuEntries(menu)).toEqual(['add-section', ...itemTypes.map(type => `add-${type}`), 'add-option']);
    menuEntry(menu, 'add-option').click();
    const put = expectPut();
    expect(sectionItems(put.sections)[1]['options']).toEqual([
      { value: 'S', text: { en: 'Small', da: 'Lille' } },
      { value: 'unknown', text: { en: 'New Option', da: 'Ny Mulighed' } },
    ]);
    put.request.flush(practical(4));
    fixture.detectChanges();

    const email = firstItems(component)[0];
    expect(component.canAddOption(email.uid)).toBe(false);
    expect(component.canAddOption((firstItems(component)[1].options ?? [])[0].uid)).toBe(true);
  });

  it("puts new elements where the previous system's editor did", () => {
    const fixture = render();
    const component = fixture.componentInstance;
    const contact = loaded(component).page.sections[0];
    const [email, select] = firstItems(component);
    const small = (select.options ?? [])[0];
    const headlines = (sections: JsonObject[]) => sections.map(section => section['headline'] ?? section['module']);
    const newSection = { en: 'New Section', da: 'Ny Sektion' };

    // From the page: a section goes last
    component.addSection(null);
    let put = expectPut();
    expect(headlines(put.sections)).toEqual([{ en: 'Contact', da: 'Kontakt' }, 'food', newSection]);
    put.request.flush(practical(4));

    // From an item: a section goes after the item's section
    component.addSection(email.uid);
    put = expectPut(4);
    expect(headlines(put.sections)).toEqual([{ en: 'Contact', da: 'Kontakt' }, newSection, 'food', newSection]);
    put.request.flush(practical(5));

    // From an option: an item goes after the option's item; a paragraph gets no infosys_id
    component.addItem(small.uid, 'paragraph');
    put = expectPut(5);
    expect(sectionItems(put.sections).map(item => item['type'])).toEqual(['email', 'select', 'paragraph']);
    expect(sectionItems(put.sections)[2]).toEqual({ type: 'paragraph', text: { en: 'New Item', da: 'Nyt Element' } });
    put.request.flush(practical(6));

    // From an option: an option goes after it; from an email: no option
    component.addOption(email.uid);
    http.expectNone(`${url}/practical`);
    component.addOption(small.uid);
    put = expectPut(6);
    expect((sectionItems(put.sections)[1]['options'] as JsonObject[]).map(option => option['value'])).toEqual([
      'S',
      'unknown',
    ]);
    put.request.flush(practical(7));

    // From the section: an item goes first
    component.addItem(contact.uid, 'email');
    put = expectPut(7);
    expect(sectionItems(put.sections).map(item => item['type'])).toEqual(['email', 'email', 'select', 'paragraph']);
    put.request.flush(practical(8));
  });

  it('moves an element with its own buttons and keeps the button in reach', () => {
    const changed = practical();
    sectionItems(changed.definition['sections'] as JsonObject[]).push({
      type: 'paragraph',
      text: { en: 'Note', da: 'Note' },
    });
    const fixture = render(changed);
    const component = fixture.componentInstance;
    const [email, select, note] = firstItems(component);

    button(actions(fixture, email.uid), 'move-down').click();
    const put = expectPut();
    expect(sectionItems(put.sections).map(item => item['type'])).toEqual(['select', 'email', 'paragraph']);
    put.request.flush(practical(4));
    fixture.detectChanges();

    expect(firstItems(component).map(item => item.uid)).toEqual([select.uid, email.uid, note.uid]);
    // Focus stays on the moved element's button, so it can be pressed again
    expect(document.activeElement).toBe(button(actions(fixture, email.uid), 'move-down'));
  });

  it('deletes an element after asking', () => {
    const fixture = render();
    const email = firstItems(fixture.componentInstance)[0];
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);

    button(actions(fixture, email.uid), 'delete').click();
    expect(confirm).toHaveBeenCalledWith('signupPages.confirmDelete');
    http.expectNone(`${url}/practical`);

    confirm.mockReturnValue(true);
    button(actions(fixture, email.uid), 'delete').click();
    const put = expectPut();
    expect(sectionItems(put.sections).map(item => item['infosys_id'])).toEqual(['size']);
    put.request.flush(practical(4));
    fixture.detectChanges();
    expect(element(fixture).querySelector(`[data-uid="${email.uid}"]`)).toBeNull();
  });

  it('checks Avanceret before sending it, and shows what the server refuses', () => {
    const fixture = render();
    const advanced = input(fixture, '.signup-page-item[data-type="select"] .advanced textarea');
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
    view(fixture, 'en');
    const title = input(fixture, '.signup-page .field-title-en input');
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
    expect(input(fixture, '.signup-page .field-title-en input').value).toBe('Practical info');
  });

  it('formats the selected field only, through its named action or field shortcut', () => {
    const fixture = render();
    view(fixture, 'en');
    const text = input(fixture, '.signup-page-item[data-type="email"] .field-text-en textarea');
    text.focus();
    text.setSelectionRange(0, 5);
    key(document.body, 'b', { ctrlKey: true });
    expect(text.value).toBe('Email');

    const action = element(fixture).querySelector(
      '.signup-page-item[data-type="email"] .format-tools button',
    ) as HTMLButtonElement;
    action.click();
    fixture.detectChanges();
    expect(text.value).toBe('[b]Email[/b]');
    key(text, 'Escape');
    fixture.detectChanges();

    text.focus();
    text.setSelectionRange(0, 5);
    key(text, 'b', { ctrlKey: true });
    fixture.detectChanges();
    expect(text.value).toBe('[b]Email[/b]');
    expect(fixture.componentInstance.isChanged(firstItems(fixture.componentInstance)[0].uid, 'text.en')).toBe(true);
  });

  it('keeps each page while switching, and says when a page is unknown', () => {
    const fixture = render();
    view(fixture, 'en');
    const title = input(fixture, '.signup-page .field-title-en input');
    type(fixture, title, 'Changed');

    params.next(convertToParamMap({ key: 'welcome' }));
    http
      .expectOne(`${url}/welcome`)
      .flush({ key: 'welcome', revision: 0, definition: { ...definition(), sections: [] } } satisfies SignupFormPage);
    fixture.detectChanges();
    expect(element(fixture).querySelector('.nav-page[aria-current="page"]')?.getAttribute('href')).toBe(
      '/management/signup-pages/welcome',
    );

    // Back again: not fetched again, and the unsaved title is still there
    params.next(convertToParamMap({ key: 'practical' }));
    fixture.detectChanges();
    expect(input(fixture, '.signup-page .field-title-en input').value).toBe('Changed');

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
