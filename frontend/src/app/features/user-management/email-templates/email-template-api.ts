import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

export interface EmailTemplateSummary {
  key: string;
  name: string;
  category: string;
  sourceStatus: string;
  languages: readonly string[];
}

export interface EmailTemplateContent {
  subject: string;
  body: string;
}

export interface EmailTemplate extends EmailTemplateSummary, EmailTemplateContent {
  language: string;
  revision: number;
  placeholders: readonly { key: string; label: string; example: string; required: boolean }[];
  sourcePaths: readonly string[];
}

@Injectable({ providedIn: 'root' })
export class EmailTemplateApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/management/email-templates';

  public list() {
    return this.http.get<EmailTemplateSummary[]>(this.base);
  }

  public get(key: string, language: string) {
    return this.http.get<EmailTemplate>(this.path(key, language));
  }

  public save(key: string, language: string, value: EmailTemplateContent & { revision: number }) {
    return this.http.put<EmailTemplate>(this.path(key, language), value);
  }

  public preview(key: string, language: string, value: EmailTemplateContent) {
    return this.http.post<EmailTemplateContent>(this.path(key, language) + '/preview', value);
  }

  private path(key: string, language: string) {
    return [this.base, encodeURIComponent(key), encodeURIComponent(language)].join('/');
  }
}
