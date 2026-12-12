import { DOCUMENT } from '@angular/common';
import { Injectable, inject, signal } from '@angular/core';

export type Appearance = 'light' | 'dark';

const storageKey = 'fastasys.appearance';

@Injectable({ providedIn: 'root' })
export class AppearanceService {
  private readonly document = inject(DOCUMENT);
  private readonly preference = signal<Appearance>('light');
  readonly appearance = this.preference.asReadonly();

  constructor() {
    let initial: Appearance = this.document.defaultView?.matchMedia?.('(prefers-color-scheme: dark)').matches
      ? 'dark'
      : 'light';
    try {
      const stored = this.document.defaultView?.localStorage.getItem(storageKey);
      if (stored === 'light' || stored === 'dark') initial = stored;
    } catch {
      // The switcher still works for the current page when storage is unavailable.
    }
    this.apply(initial);
  }

  public setAppearance(appearance: Appearance): void {
    this.apply(appearance);
    try {
      this.document.defaultView?.localStorage.setItem(storageKey, appearance);
    } catch {
      // Some browser privacy settings block storage.
    }
  }

  private apply(appearance: Appearance): void {
    this.preference.set(appearance);
    this.document.documentElement.dataset['appearance'] = appearance;
  }
}
