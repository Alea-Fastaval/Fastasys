import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ComponentCatalogComponent } from './component-catalog';

describe('Component catalog', () => {
  let fixture: ComponentFixture<ComponentCatalogComponent>;
  let root: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [ComponentCatalogComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    fixture = TestBed.createComponent(ComponentCatalogComponent);
    root = fixture.nativeElement as HTMLElement;
    TestBed.inject(HttpTestingController).expectOne('/assets/i18n/en.json').flush({});
    fixture.detectChanges();
    await fixture.whenStable();
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('uses shared controls and gives every catalogue group a stable destination', () => {
    for (const section of fixture.componentInstance.sections) {
      expect(root.querySelector(`a[href$="#${section.id}"]`)).not.toBeNull();
      expect(root.querySelector(`section#${section.id}`)).not.toBeNull();
    }
    expect(root.querySelectorAll('#buttons .samples button:disabled')).toHaveLength(4);
    expect(root.querySelector('#forms input[type="date"]')).not.toBeNull();
    expect(root.querySelector('#forms input[type="datetime-local"]')).not.toBeNull();
    expect(root.querySelector('#forms app-select')).not.toBeNull();
    expect(root.querySelector('#forms app-checkbox')).not.toBeNull();
    expect(root.querySelector('#cards app-card')).not.toBeNull();
  });

  it('names the public selectors next to each example heading, not its inputs', () => {
    const selectors = {
      buttons: ['app-button'],
      forms: ['app-input', 'app-select', 'app-checkbox', 'app-date-picker'],
      tables: ['app-table'],
      cards: ['app-card', 'app-divider'],
      feedback: ['app-notification', 'app-badge'],
      icons: ['app-icon'],
    };
    for (const [section, names] of Object.entries(selectors)) {
      const header = root.querySelector(`#${section} > header`);
      const heading = header?.querySelector('h2');
      expect([...(heading?.querySelectorAll('code') ?? [])].map(code => code.textContent)).toEqual(names);
      expect(header?.querySelector(':scope > code')).toBeNull();
    }
    expect(root.querySelector('#tables-title')?.textContent).not.toContain('disableStripedRows');
  });

  it('uses striped table rows by default and lets you turn them off', async () => {
    const table = root.querySelector('#tables nz-table');
    const checkbox = root.querySelector<HTMLInputElement>('#tables input[type="checkbox"]');
    expect(table).not.toBeNull();
    expect(checkbox).not.toBeNull();
    expect(table?.classList.contains('fs-table-unstriped')).toBe(false);

    checkbox?.click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(table?.classList.contains('fs-table-unstriped')).toBe(true);

    checkbox?.click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(table?.classList.contains('fs-table-unstriped')).toBe(false);
  });

  it('can toggle the pressed button and switch to empty and back without calling an API', async () => {
    const click = async (label: string) => {
      const button = [...root.querySelectorAll('button')].find(item => item.textContent?.trim() === label);
      expect(button).toBeDefined();
      button?.click();
      fixture.detectChanges();
      await fixture.whenStable();
    };

    const pressedButton = root.querySelector('#buttons button[aria-pressed]');
    expect(pressedButton?.getAttribute('aria-pressed')).toBe('true');
    await click('catalog.toggle');
    expect(pressedButton?.getAttribute('aria-pressed')).toBe('false');

    expect(root.querySelector('#tables tbody')?.textContent).toContain('catalog.sampleRoom');
    await click('catalog.tableState.empty');
    expect(root.querySelector('#tables tbody')?.textContent).not.toContain('catalog.sampleRoom');
    await click('catalog.tableState.loading');
    expect(fixture.componentInstance.tableState()).toBe('loading');
    await click('catalog.tableState.data');
    expect(root.querySelector('#tables tbody')?.textContent).toContain('catalog.sampleRoom');
  });
});
