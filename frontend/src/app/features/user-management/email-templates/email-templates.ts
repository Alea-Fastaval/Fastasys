import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CanActivateFn, CanDeactivateFn, Router } from '@angular/router';
import { Badge, Button, Card, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { EMAIL_TEMPLATE_EDIT, EMAIL_TEMPLATE_VIEW } from '@shared/types/module-privileges';
import { EmailTemplate, EmailTemplateApi, EmailTemplateContent, EmailTemplateSummary } from './email-template-api';

export const emailTemplateAccessGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(...EMAIL_TEMPLATE_VIEW) || inject(Router).createUrlTree(['/']);

export const emailTemplateUnsavedGuard: CanDeactivateFn<EmailTemplatesComponent> = component => component.canLeave();

type Field = 'subject' | 'body';

@Component({
  selector: 'app-email-templates',
  imports: [Badge, Button, Card, Input, TranslatePipe],
  templateUrl: './email-templates.html',
  styleUrl: './email-templates.scss',
  host: { '(window:beforeunload)': 'beforeUnload($event)' },
})
export class EmailTemplatesComponent implements OnInit {
  private readonly api = inject(EmailTemplateApi);
  private readonly auth = inject(AuthService);
  public readonly canEdit = computed(() => this.auth.hasPrivilege(EMAIL_TEMPLATE_EDIT));
  private readonly destroy = inject(DestroyRef);
  private readonly i18n = inject(TranslationService);
  private readonly subjectInput = viewChild<Input>('subjectInput');
  private readonly bodyInput = viewChild<Input>('bodyInput');

  public readonly catalog = signal<readonly EmailTemplateSummary[]>([]);
  public readonly groups = computed(() => {
    const groups = new Map<string, EmailTemplateSummary[]>();
    for (const entry of this.catalog()) {
      if (!groups.has(entry.category)) groups.set(entry.category, []);
      groups.get(entry.category)?.push(entry);
    }
    return [...groups].map(([category, entries]) => ({ category, entries }));
  });
  public readonly selected = signal<EmailTemplateSummary | null>(null);
  public readonly language = signal<string | null>(null);
  public readonly template = signal<EmailTemplate | null>(null);
  public readonly subject = signal('');
  public readonly body = signal('');
  public readonly focusedField = signal<Field>('body');
  public readonly previewResult = computed<EmailTemplateContent | null>(() => {
    const template = this.template();
    if (!template) return null;

    // Use the catalogue's fictional examples; drafts stay in the browser until saved.
    const examples = new Map(template.placeholders.map(({ key, example }) => [key, example]));
    const render = (text: string) =>
      text.replace(/\{\{([A-Za-z][A-Za-z0-9]*)\}\}/g, (token, key: string) => examples.get(key) ?? token);
    return { subject: render(this.subject()), body: render(this.body()) };
  });
  public readonly error = signal<string | null>(null);
  public readonly catalogLoading = signal(false);
  public readonly detailLoading = signal(false);
  public readonly saving = signal(false);
  public readonly saved = signal(false);
  public readonly dirty = computed(() => {
    const original = this.template();
    return !!original && (this.subject() !== original.subject || this.body() !== original.body);
  });
  public readonly maxSubject = 200;
  public readonly maxBody = 20000;
  public readonly valid = computed(
    () =>
      this.subject().trim().length > 0 &&
      this.subject().length <= this.maxSubject &&
      !/[\r\n]/.test(this.subject()) &&
      this.body().trim().length > 0 &&
      this.body().length <= this.maxBody,
  );
  public readonly selectionLocked = computed(() => this.dirty() || this.detailLoading() || this.saving());

  public ngOnInit() {
    this.loadCatalog();
  }

  public loadCatalog() {
    if (this.catalogLoading()) return;
    this.catalogLoading.set(true);
    this.error.set(null);
    this.api
      .list()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: entries => {
          this.catalog.set(entries);
          this.catalogLoading.set(false);
          const first = entries.find(entry => entry.languages.length > 0);
          if (first) this.selectTemplate(first);
        },
        error: (error: HttpErrorResponse) => {
          this.error.set(error.status === 403 ? 'forbidden' : 'loadFailed');
          this.catalogLoading.set(false);
        },
      });
  }

  public selectTemplate(entry: EmailTemplateSummary) {
    if (this.selectionLocked() || !entry.languages.length || this.selected()?.key === entry.key) return;
    this.selected.set(entry);
    const preferred = this.i18n.currentLang();
    const language = entry.languages.includes(preferred) ? preferred : entry.languages[0];
    this.loadTemplate(entry, language);
  }

  public selectLanguage(language: string) {
    const selected = this.selected();
    if (!selected?.languages.includes(language) || this.selectionLocked() || this.language() === language) return;
    this.loadTemplate(selected, language);
  }

  public retryDetail() {
    const selected = this.selected();
    const language = this.language();
    if (selected && language && !this.selectionLocked()) this.loadTemplate(selected, language);
  }

  public edit(field: Field, value: string) {
    if (!this.canEdit() || this.saving()) return;
    this.focusedField.set(field);
    this[field].set(value);
    this.saved.set(false);
    if (this.error() !== 'conflict') this.error.set(null);
  }

  public canInsertPlaceholder(key: string): boolean {
    return this.focusedField() === 'body' || key === 'eventYear' || key === 'siteName';
  }

  public insertPlaceholder(key: string) {
    if (
      !this.canEdit() ||
      this.saving() ||
      !this.canInsertPlaceholder(key) ||
      !this.template()?.placeholders.some(item => item.key === key)
    )
      return;
    const field = this.focusedField();
    const input = field === 'subject' ? this.subjectInput() : this.bodyInput();
    const text = this[field]();
    const start = input?.selectionStart ?? text.length;
    const end = input?.selectionEnd ?? start;
    const token = '{{' + key + '}}';
    const value = text.slice(0, start) + token + text.slice(end);
    if (value.length > (field === 'subject' ? this.maxSubject : this.maxBody)) return;
    this.edit(field, value);
    if (input) {
      // ngModel will write the same value next; set it now so the caret can be restored.
      input.writeValue(value);
      input.focus();
      input.setSelectionRange(start + token.length, start + token.length);
    }
  }

  public save() {
    const template = this.template();
    if (!this.canEdit() || !template || !this.dirty() || !this.valid() || this.saving() || this.error() === 'conflict')
      return;
    this.saving.set(true);
    this.saved.set(false);
    this.error.set(null);
    this.api
      .save(template.key, template.language, { ...this.content(), revision: template.revision })
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: updated => {
          this.saving.set(false);
          this.show(updated);
          this.saved.set(true);
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          this.error.set(this.errorKey(error, 'saveFailed'));
        },
      });
  }

  public discard() {
    const original = this.template();
    if (!original || !this.dirty() || this.saving()) return;
    if (this.error() === 'conflict') {
      this.loadTemplate(original, original.language);
    } else {
      this.show(original);
    }
  }

  public canLeave(): boolean {
    if (this.saving()) return false;
    return !this.dirty() || globalThis.confirm(this.i18n.translate('emailTemplates.leave'));
  }

  public beforeUnload(event: BeforeUnloadEvent) {
    if (this.dirty() || this.saving()) event.preventDefault();
  }

  public translatedOr(key: string, fallback: string): string {
    this.i18n.translations();
    const translated = this.i18n.translate(key);
    return translated === key ? fallback : translated;
  }

  private loadTemplate(entry: EmailTemplateSummary, language: string) {
    this.language.set(language);
    this.template.set(null);
    this.detailLoading.set(true);
    this.error.set(null);
    this.saved.set(false);
    this.api
      .get(entry.key, language)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: result => {
          this.detailLoading.set(false);
          this.show(result);
        },
        error: (error: HttpErrorResponse) => {
          this.detailLoading.set(false);
          this.error.set(error.status === 403 ? 'forbidden' : 'loadFailed');
        },
      });
  }

  private show(template: EmailTemplate) {
    this.template.set(template);
    this.subject.set(template.subject);
    this.body.set(template.body);
    this.focusedField.set('body');
    this.error.set(null);
    this.saved.set(false);
  }

  private content(): EmailTemplateContent {
    return { subject: this.subject(), body: this.body() };
  }

  private errorKey(error: HttpErrorResponse, fallback: string): string {
    switch (error.status) {
      case 400:
        switch (error.error?.code) {
          case 'invalid_subject':
            return 'invalidSubject';
          case 'invalid_body':
            return 'invalidBody';
          case 'invalid_placeholder':
            return 'invalidPlaceholder';
          case 'missing_placeholder':
            return 'missingPlaceholder';
          default:
            return 'invalid';
        }
      case 403:
        return 'forbidden';
      case 409:
        return 'conflict';
      default:
        return fallback;
    }
  }
}
