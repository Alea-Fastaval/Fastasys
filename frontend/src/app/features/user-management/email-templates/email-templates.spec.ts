import '@angular/compiler';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import en from '../../../../../public/assets/i18n/en.json';
import { AuthService } from '@shared/services';
import { EmailTemplate, EmailTemplateSummary } from './email-template-api';
import { EMAIL_TEMPLATE_EDIT, EMAIL_TEMPLATE_VIEW } from '@shared/types/module-privileges';
import { EmailTemplatesComponent, emailTemplateAccessGuard } from './email-templates';

const api = '/api/management/email-templates';
const summary: EmailTemplateSummary = {
  key: 'signup-confirmation',
  name: 'Signup confirmation',
  category: 'registration',
  sourceStatus: 'ported',
  languages: ['da', 'en'],
};
const historical: EmailTemplateSummary = {
  key: 'evaluation',
  name: 'Evaluation',
  category: 'event',
  sourceStatus: 'reference',
  languages: ['da', 'en'],
};
const template: EmailTemplate = {
  ...summary,
  language: 'en',
  subject: 'Registration {{eventYear}}',
  body: 'Hello {{firstName}}\nWelcome {{participantNumber}}',
  revision: 3,
  sourcePaths: ['include/templates/participant/sendsignupemailen.phtml'],
  placeholders: [
    { key: 'firstName', label: 'First name', example: 'Sam', required: true },
    { key: 'participantNumber', label: 'Participant number', example: '123', required: true },
    { key: 'eventYear', label: 'Year', example: '2027', required: false },
  ],
};

describe('Email template editor', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<EmailTemplatesComponent>;
  let editor: boolean;

  beforeEach(() => {
    editor = true;
    localStorage.setItem('fastasys_lang', 'en');
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AuthService, useValue: { hasPrivilege: (key: string) => key === EMAIL_TEMPLATE_EDIT && editor } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    localStorage.removeItem('fastasys_lang');
    vi.restoreAllMocks();
  });

  function start() {
    fixture = TestBed.createComponent(EmailTemplatesComponent);
    fixture.detectChanges();
    http.expectOne({ method: 'GET', url: api }).flush([summary, historical]);
    http.expectOne({ method: 'GET', url: api + '/signup-confirmation/en' }).flush(template);
    http.expectOne('/assets/i18n/en.json').flush(en);
    fixture.detectChanges();
  }

  function button(selector: string): HTMLButtonElement {
    const control = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(selector + ' button');
    if (!control) throw new Error('Missing button: ' + selector);
    return control;
  }

  function input(selector: string, value: string) {
    const field = fixture.nativeElement.querySelector(selector) as HTMLInputElement | HTMLTextAreaElement;
    field.value = value;
    field.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
    return field;
  }

  it('shows the saved template and example without editing or sending controls for readers', () => {
    editor = false;
    start();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('form')).toBeNull();
    expect(host.querySelector('[data-action="save"], [data-placeholder]')).toBeNull();
    expect(host.textContent).toContain(template.subject);
    expect(host.querySelector('.preview-subject')?.textContent).toBe('Registration 2027');
    fixture.componentInstance.edit('subject', 'Not editable');
    fixture.componentInstance.save();
    expect(fixture.componentInstance.subject()).toBe(template.subject);
    http.expectNone(request => request.method !== 'GET');
  });

  it('switches language and identifies a historical template', async () => {
    start();
    button('[data-language="da"]').click();
    http
      .expectOne({ method: 'GET', url: api + '/signup-confirmation/da' })
      .flush({ ...template, language: 'da', subject: 'Tilmelding' });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('#email-template-subject').value).toBe('Tilmelding');
    expect(fixture.nativeElement.querySelector('.preview-subject').textContent).toBe('Tilmelding');

    button('[data-template="evaluation"]').click();
    http
      .expectOne({ method: 'GET', url: api + '/evaluation/en' })
      .flush({ ...template, ...historical, language: 'en' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Historical · review before use');
  });

  it('inserts a dynamic field at the caret and previews unsaved text as inert content', () => {
    start();
    const field = input('#email-template-body', 'Hello ');
    field.dispatchEvent(new Event('focusin', { bubbles: true }));
    field.setSelectionRange(6, 6);
    button('[data-placeholder="firstName"]').click();
    fixture.detectChanges();
    expect(field.value).toBe('Hello {{firstName}}');

    input('#email-template-body', '<b>{{firstName}}</b>');
    const output = fixture.nativeElement.querySelector('.preview-body');
    expect(output.textContent).toContain('<b>Sam</b>');
    expect(output.querySelector('b')).toBeNull();
    http.expectNone(request => request.method !== 'GET');
  });

  it('offers only backend-approved fields when editing a subject', () => {
    start();
    const field = input('#email-template-subject', 'An event in ');
    field.dispatchEvent(new Event('focusin', { bubbles: true }));
    field.setSelectionRange(field.value.length, field.value.length);
    fixture.detectChanges();
    expect(button('[data-placeholder="firstName"]').disabled).toBe(true);
    button('[data-placeholder="eventYear"]').click();
    fixture.detectChanges();
    expect(field.value).toBe('An event in {{eventYear}}');
  });

  it('disables switching while editing and saves against the current revision', () => {
    start();
    const field = input('#email-template-body', 'Hello {{firstName}}! New welcome');
    expect(button('[data-template="evaluation"]').disabled).toBe(true);
    expect(button('[data-language="da"]').disabled).toBe(true);
    button('[data-action="save"]').click();
    const save = http.expectOne({ method: 'PUT', url: api + '/signup-confirmation/en' });
    expect(save.request.body).toEqual({ body: field.value, subject: template.subject, revision: 3 });
    save.flush({ ...template, revision: 4, body: field.value });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No email was sent.');
    expect(button('[data-template="evaluation"]').disabled).toBe(false);
  });

  it('keeps unsaved text on a conflict until the user discards it and reloads', async () => {
    start();
    input('#email-template-body', 'My unsaved draft');
    button('[data-action="save"]').click();
    http
      .expectOne({ method: 'PUT', url: api + '/signup-confirmation/en' })
      .flush({ code: 'revision_conflict' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    const field = input('#email-template-body', 'My updated unsaved draft');
    expect(field.value).toBe('My updated unsaved draft');
    expect(button('[data-action="save"]').disabled).toBe(true);
    expect(fixture.nativeElement.querySelector('[role="alert"]').textContent).toContain('Another editor');
    vi.spyOn(globalThis, 'confirm').mockReturnValue(false);
    expect(fixture.componentInstance.canLeave()).toBe(false);

    button('[data-action="discard"]').click();
    http
      .expectOne({ method: 'GET', url: api + '/signup-confirmation/en' })
      .flush({ ...template, body: 'Saved by the other editor', revision: 4 });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('#email-template-body').value).toBe('Saved by the other editor');
  });

  it('shows the saved template immediately and updates unsaved text without a request', () => {
    start();
    const page = fixture.nativeElement as HTMLElement;
    const previewSubject = () => page.querySelector('.preview-subject')?.textContent;
    const previewBody = () => page.querySelector('.preview-body')?.textContent;
    expect(previewSubject()).toBe('Registration 2027');
    expect(previewBody()).toBe('Hello Sam\nWelcome 123');

    input('#email-template-subject', 'Notes for {{eventYear}}');
    input('#email-template-body', 'Hi {{firstName}}, {{incomplete');
    expect(previewSubject()).toBe('Notes for 2027');
    expect(previewBody()).toBe('Hi Sam, {{incomplete');
    button('[data-action="discard"]').click();
    fixture.detectChanges();
    expect(previewBody()).toBe('Hello Sam\nWelcome 123');
    http.expectNone(request => request.method !== 'GET');
  });
});

describe('Email template route', () => {
  it('checks the view and edit privileges before exposing the page', () => {
    const hasPrivilege = vi.fn().mockReturnValue(false);
    TestBed.configureTestingModule({
      providers: [provideRouter([]), { provide: AuthService, useValue: { hasPrivilege } }],
    });
    const check = () => TestBed.runInInjectionContext(() => emailTemplateAccessGuard({} as never, {} as never));
    expect(check()).toEqual(TestBed.inject(Router).createUrlTree(['/']));
    expect(hasPrivilege).toHaveBeenCalledWith(...EMAIL_TEMPLATE_VIEW);
    hasPrivilege.mockReturnValue(true);
    expect(check()).toBe(true);
  });
});
