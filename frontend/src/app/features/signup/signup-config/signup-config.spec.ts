import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { SignupConfigModule } from '@shared/types';
import { SignupConfigComponent, configTree } from './signup-config';

const url = '/api/management/signup-form/config';

const main = (revision = 0, ageYoung = 21): SignupConfigModule => ({
  key: 'main',
  revision,
  definition: {
    age_young: ageYoung,
    birth: 'birthdate',
    main_signup_only: { pages: ['activity', 'food'] },
    errors: { required: { en: 'This input may not be empty', da: 'Feltet må ikke være tomt' } },
  },
});

const modules = (): SignupConfigModule[] => [
  { key: 'food', revision: 0, definition: { headline: { en: 'Food', da: 'Mad' } } },
  main(),
];

describe('configTree', () => {
  it('lists the settings in file order, list entries by index', () => {
    const tree = configTree(main().definition);

    expect(tree.map(node => [node.name, node.kind])).toEqual([
      ['age_young', 'number'],
      ['birth', 'text'],
      ['main_signup_only', 'group'],
      ['errors', 'group'],
    ]);
    expect(tree[2].children[0].children.map(node => [node.path, node.value])).toEqual([
      [['main_signup_only', 'pages', '0'], 'activity'],
      [['main_signup_only', 'pages', '1'], 'food'],
    ]);
    expect(configTree({ open: true, nothing: null }).map(node => node.kind)).toEqual(['boolean', 'empty']);
  });
});

describe('SignupConfigComponent', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SignupConfigComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const render = () => {
    const fixture = TestBed.createComponent(SignupConfigComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    http.expectOne(url).flush(modules());
    fixture.componentInstance.moduleKey.set('main');
    fixture.detectChanges();
    return fixture;
  };

  const field = (fixture: ReturnType<typeof render>, path: string) => {
    const element = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement | HTMLTextAreaElement>(
      `[data-path="${path}"] input, [data-path="${path}"] textarea`,
    );
    if (!element) throw new Error(`No field ${path}`);
    return element;
  };

  const type = (fixture: ReturnType<typeof render>, element: HTMLInputElement | HTMLTextAreaElement, value: string) => {
    element.value = value;
    element.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
  };

  const key = (element: HTMLElement, key: string, init: KeyboardEventInit = {}) =>
    element.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...init }));

  it('repairs a missing configuration only after the operator confirms and reloads the defaults', () => {
    const fixture = TestBed.createComponent(SignupConfigComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    http.expectOne(url).flush([]);
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    const open = host.querySelector<HTMLButtonElement>('.repair-control button');
    if (!open) throw new Error('Missing repair action');
    open.click();
    fixture.detectChanges();
    http.expectNone('/api/management/signup-form/repair');
    const confirm = host.querySelector<HTMLButtonElement>('.repair-actions button');
    if (!confirm) throw new Error('Missing repair confirmation');
    confirm.click();
    const request = http.expectOne('/api/management/signup-form/repair');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ confirmed: true });
    request.flush({ pagesRepaired: 1, configModulesAdded: 8 });
    http.expectOne(url).flush(modules());
    fixture.detectChanges();
    expect(host.querySelector('.repair-actions')).toBeNull();
    expect(fixture.componentInstance.moduleKey()).toBe('main');
    expect(host.querySelector('.repair-control [role="status"]')?.textContent).toContain('signupConfig.repairResult');
    expect(field(fixture, 'age_young').value).toBe('21');
  });

  it("shows the chosen module's settings, numbers as numbers", () => {
    const fixture = render();
    const element = fixture.nativeElement as HTMLElement;

    expect(field(fixture, 'age_young').type).toBe('number');
    expect(field(fixture, 'age_young').value).toBe('21');
    expect(field(fixture, 'birth').tagName).toBe('TEXTAREA');
    expect(field(fixture, 'errors::required::da').value).toBe('Feltet må ikke være tomt');
    expect(Array.from(element.querySelectorAll('legend')).map(legend => legend.textContent?.trim())).toEqual([
      'main_signup_only',
      'pages',
      'errors',
      'required',
    ]);
  });

  it('sends a number as a number, and saves it with Enter', () => {
    const fixture = render();
    const age = field(fixture, 'age_young');

    type(fixture, age, '22');
    key(age, 'Enter');
    const request = http.expectOne(`${url}/main/value`);
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ path: ['age_young'], value: 22 });
    request.flush(main(1, 22));
    fixture.detectChanges();

    expect(field(fixture, 'age_young').value).toBe('22');
    expect((fixture.nativeElement as HTMLElement).querySelector('.text-submit')).toBeNull();
  });

  it('refuses an empty number without asking the server', () => {
    const fixture = render();
    const age = field(fixture, 'age_young');

    type(fixture, age, '');
    key(age, 'Enter');
    fixture.detectChanges();

    http.expectNone(`${url}/main/value`);
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('[data-path="age_young"] .error')?.textContent?.trim(),
    ).toBe('signupConfig.notANumber');
  });

  it('saves a list entry, and a text with Ctrl+Enter but not Enter', () => {
    const fixture = render();
    const page = field(fixture, 'main_signup_only::pages::1');

    type(fixture, page, 'wear');
    key(page, 'Enter');
    http.expectNone(`${url}/main/value`);

    key(page, 'Enter', { ctrlKey: true });
    const request = http.expectOne(`${url}/main/value`);
    expect(request.request.body).toEqual({ path: ['main_signup_only', 'pages', '1'], value: 'wear' });
    request.flush(main(1));
  });

  it('undoes a change with Esc, and shows what the server refuses', () => {
    const fixture = render();
    const birth = field(fixture, 'birth');

    type(fixture, birth, 'birthday');
    key(birth, 'Escape');
    fixture.detectChanges();
    expect(birth.value).toBe('birthdate');

    type(fixture, birth, 'birthday');
    (
      (fixture.nativeElement as HTMLElement).querySelector('app-button.text-submit button') as HTMLButtonElement
    ).click();
    http
      .expectOne(`${url}/main/value`)
      .flush({ message: 'The value must be a text' }, { status: 400, statusText: 'Bad request' });
    fixture.detectChanges();

    expect(
      (fixture.nativeElement as HTMLElement).querySelector('[data-path="birth"] .error')?.textContent?.trim(),
    ).toBe('signupConfig.refused');
    expect(birth.value).toBe('birthday');
  });
});
