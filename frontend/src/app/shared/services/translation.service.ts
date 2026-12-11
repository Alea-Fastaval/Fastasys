import { DOCUMENT } from '@angular/common';
import { Injectable, signal, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';

export type SupportedLang = 'en' | 'da';

const languageStorageKey = 'fastasys_lang';

@Injectable({
  providedIn: 'root',
})
export class TranslationService {
  private readonly http = inject(HttpClient);

  private readonly document = inject(DOCUMENT);

  public readonly currentLang = signal<SupportedLang>('da');
  public readonly translations = signal<Record<string, any>>({});

  constructor() {
    let initial: SupportedLang = 'da';
    try {
      const saved = this.document.defaultView?.localStorage.getItem(languageStorageKey);
      if (saved === 'en' || saved === 'da') initial = saved;
    } catch {
      // Translation still works when browser storage is unavailable.
    }
    this.applyLanguage(initial);
  }

  public setLanguage(lang: SupportedLang): void {
    this.applyLanguage(lang);
    try {
      this.document.defaultView?.localStorage.setItem(languageStorageKey, lang);
    } catch {
      // This page keeps the selected language even when it cannot be saved.
    }
  }

  private applyLanguage(lang: SupportedLang): void {
    this.currentLang.set(lang);
    this.document.documentElement.lang = lang;
    this.http.get<Record<string, any>>(`/assets/i18n/${lang}.json`).subscribe({
      next: dictionary => {
        if (this.currentLang() === lang) this.translations.set(dictionary);
      },
      error: err => console.error(`Failed to load translation file for ${lang}`, err),
    });
  }

  public translate(key: string, params?: Record<string, string>): string {
    if (!key) return '';
    const dict = this.translations();
    const parts = key.split('.');
    let current: any = dict;

    for (const part of parts) {
      if (current && typeof current === 'object' && part in current) {
        current = current[part];
      } else {
        return key;
      }
    }

    if (typeof current !== 'string') return key;

    let result = current;
    if (params) {
      Object.keys(params).forEach(paramKey => {
        result = result.replace(new RegExp(`{{\\s*${paramKey}\\s*}}`, 'g'), params[paramKey]);
      });
    }

    return result;
  }
}
