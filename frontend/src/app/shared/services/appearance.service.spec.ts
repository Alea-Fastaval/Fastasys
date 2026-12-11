import { DOCUMENT } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { AppearanceService } from './appearance.service';

describe('AppearanceService', () => {
  function load(prefersDark: boolean, saved: string | null = null) {
    const dataset: Record<string, string> = {};
    const localStorage = { getItem: vi.fn(() => saved), setItem: vi.fn() };
    const matchMedia = vi.fn(() => ({ matches: prefersDark }));
    TestBed.configureTestingModule({
      providers: [
        { provide: DOCUMENT, useValue: { defaultView: { localStorage, matchMedia }, documentElement: { dataset } } },
      ],
    });
    return { appearance: TestBed.inject(AppearanceService), dataset, localStorage, matchMedia };
  }

  it.each([
    [true, 'dark'],
    [false, 'light'],
  ] as const)('starts with the browser preference (dark: %s) without saving an override', (prefersDark, expected) => {
    const { appearance, dataset, localStorage, matchMedia } = load(prefersDark);
    expect(matchMedia).toHaveBeenCalledWith('(prefers-color-scheme: dark)');
    expect(appearance.appearance()).toBe(expected);
    expect(dataset['appearance']).toBe(expected);
    expect(localStorage.setItem).not.toHaveBeenCalled();
  });

  it.each([
    [true, 'light'],
    [false, 'dark'],
  ] as const)(
    'restores an explicit choice even when the browser preference differs (dark: %s)',
    (prefersDark, saved) => {
      const { appearance, dataset, localStorage } = load(prefersDark, saved);
      expect(appearance.appearance()).toBe(saved);
      expect(dataset['appearance']).toBe(saved);
      const next = saved === 'light' ? 'dark' : 'light';
      appearance.setAppearance(next);
      expect(dataset['appearance']).toBe(next);
      expect(localStorage.setItem).toHaveBeenCalledWith('fastasys.appearance', next);
    },
  );
});
