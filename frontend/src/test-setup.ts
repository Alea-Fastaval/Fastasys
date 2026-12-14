/// <reference types="vitest/jsdom" />

import '@angular/compiler';
import { fastasysIcons } from './app/shared/components/icons';
import { provideNzConfig } from 'ng-zorro-antd/core/config';
import { NgModule } from '@angular/core';
import { getTestBed } from '@angular/core/testing';
import { BrowserTestingModule, platformBrowserTesting } from '@angular/platform-browser/testing';
import { beforeEach } from 'vitest';

// Use browser storage from jsdom, rather than Node 26's file-backed global Web Storage API.
Object.defineProperty(globalThis, 'localStorage', {
  value: jsdom.window.localStorage,
  configurable: true,
  writable: true,
});
beforeEach(() => {
  localStorage.clear();
  // Keep the existing feature fixtures in their explicitly selected English locale.
  // Tests that model a first visit clear this preference before creating the app.
  localStorage.setItem('fastasys_lang', 'en');
});

@NgModule({ providers: [fastasysIcons, provideNzConfig({ icon: { nzTheme: 'fill' } })] })
// eslint-disable-next-line @typescript-eslint/no-extraneous-class -- keep the providers across TestBed resets
class FastasysIconTestingModule {}

getTestBed().initTestEnvironment([BrowserTestingModule, FastasysIconTestingModule], platformBrowserTesting());
