import { DOCUMENT } from '@angular/common';
import { Injectable, inject, signal } from '@angular/core';

export type Appearance = 'system' | 'light' | 'dark';

const storageKey = 'fastasys.appearance';

@Injectable({ providedIn: 'root' })
export class AppearanceService {
  private readonly document = inject(DOCUMENT);
  private readonly preference = signal<Appearance>('system');
  readonly appearance = this.preference.asReadonly();

  constructor() {
    try {
      const stored = this.document.defaultView?.localStorage.getItem(storageKey);
      if (stored === 'light' || stored === 'dark') this.apply(stored);
    } catch {
      // The switcher still works for the current page when storage is unavailable.
    }
  }

  public setAppearance(appearance: Appearance): void {
    this.apply(appearance);
    try {
      const storage = this.document.defaultView?.localStorage;
      if (appearance === 'system') storage?.removeItem(storageKey);
      else storage?.setItem(storageKey, appearance);
    } catch {
      // Some browser privacy settings block storage.
    }
  }

  private apply(appearance: Appearance): void {
    this.preference.set(appearance);
    if (appearance === 'system') delete this.document.documentElement.dataset['appearance'];
    else this.document.documentElement.dataset['appearance'] = appearance;
  }
}
