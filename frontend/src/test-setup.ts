import { beforeEach } from 'vitest';

// Keep each jsdom window's storage rather than Node 26's global Web Storage API.
Object.defineProperty(globalThis, 'localStorage', {
  value: window.localStorage,
  configurable: true,
  writable: true,
});

// Keep existing fixtures in their explicitly selected English locale. Tests
// that model a first visit clear this preference before creating the app.
beforeEach(() => {
  localStorage.clear();
  localStorage.setItem('fastasys_lang', 'en');
});
