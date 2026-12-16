import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { fastasysIcons } from '@shared/components/icons';
import { selectLabel } from '@shared/components/select/select.testing';
import { AuthService, TranslationService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { RoomsComponent } from './rooms';

async function setup() {
  const labels: Record<string, string> = {
    'resources.roomSearch': 'Søg i alle lokalefelter',
    'resources.roomSiteSchool': 'Gymnasiet',
    'resources.roomSiteSportsCentre': 'Idrætscenteret',
    'resources.roomAttributeNo': 'Nej',
    'resources.roomAttributeYes': 'Ja',
    'resources.roomBookable': 'Kan bookes',
    'resources.roomNotBookable': 'Kan ikke bookes',
    'nav.sleepingStatistics': 'Sovestatistik',
  };
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      fastasysIcons,
      { provide: AuthService, useValue: { hasPrivilege: () => false } },
      {
        provide: TranslationService,
        useValue: {
          currentLang: signal('da'),
          translations: signal(labels),
          translate: (key: string) => labels[key] ?? key,
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(RoomsComponent);
  const page = fixture.nativeElement as HTMLElement;
  fixture.detectChanges();
  const http = TestBed.inject(HttpTestingController);
  http.expectOne('/api/rooms').flush([
    {
      id: 1,
      name: 'Alfa',
      description: 'Musikøvelokale',
      location: 'Mariagerfjord Gymnasium',
      capacity: 42,
      allowsSleeping: true,
      sleepingCapacity: 18,
      attributes: [
        { definitionId: 1, value: 'rpg-id' },
        { definitionId: 2, value: false },
        { definitionId: 3, value: 27 },
        { definitionId: 4, value: 'Ekstra\n projektorvægbeslag' },
      ],
    },
    {
      id: 2,
      name: 'Beta',
      description: '',
      location: 'Hobro Idrætscenter',
      capacity: 0,
      allowsSleeping: false,
      sleepingCapacity: 88,
      isBookable: false,
      attributes: [{ definitionId: 1, value: 'rpg-id' }],
    },
  ]);
  http.expectOne('/api/room-maps').flush([]);
  http.expectOne('/api/room-attributes').flush([
    { id: 1, name: 'Type', type: 'dropdown', options: [{ id: 'rpg-id', label: 'Spillokale (rollespil)' }] },
    { id: 2, name: 'Strøm', type: 'boolean', options: [] },
    { id: 3, name: 'Stole', type: 'integer', options: [] },
    { id: 4, name: 'Praktisk', type: 'longText', options: [] },
  ]);
  http.verify();
  fixture.detectChanges();
  await fixture.whenStable();

  async function search(value: string) {
    const input = page.querySelector<HTMLInputElement>('input[aria-label="Søg i alle lokalefelter"]');
    if (!input) throw new Error('Room search input not found');
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();
    return Array.from(page.querySelectorAll('tbody th[scope="row"]'), row => row.textContent?.trim());
  }

  return { fixture, page, search, http };
}

describe('Room toolbar', () => {
  it('shows Sleeping statistics as a disabled button on the overview', async () => {
    const { page } = await setup();
    const actions = page.querySelectorAll<HTMLButtonElement>('.page-header .actions button');
    const sleepingStatistics = Array.from(actions).find(button => button.textContent?.trim() === 'Sovestatistik');
    expect(sleepingStatistics?.disabled).toBe(true);
  });
});

describe('Room table search', () => {
  it('finds the name, description, short and full venue labels, and capacities', async () => {
    const { search } = await setup();
    for (const query of [' Alfa ', 'MUSIKØVELOKALE', 'Gymnasiet', 'Mariagerfjord', '42', '18']) {
      expect(await search(query)).toEqual(['Alfa']);
    }
    for (const query of ['Idrætscenteret', '0']) {
      expect(await search(query)).toEqual(['Beta']);
    }
    expect(await search('88')).toEqual([]); // Not a visible capacity if overnight stays are disabled.
  });

  it('finds formatted attribute values rather than internal dropdown IDs', async () => {
    const { search } = await setup();
    expect(await search('rolLEspil')).toEqual(['Alfa', 'Beta']);
    for (const query of ['nej', '27', 'projektorvægbeslag']) {
      expect(await search(query)).toEqual(['Alfa']);
    }
    expect(await search('rpg-id')).toEqual([]);
  });

  it('combines the search with the location filter and resets on an empty query', async () => {
    const { fixture, page, search } = await setup();
    selectLabel(fixture, page.querySelector('app-select'), 'Hobro Idrætscenter');
    expect(await search('rollespil')).toEqual(['Beta']);
    expect(await search('alfa')).toEqual([]);
    expect(await search('   ')).toEqual(['Beta']);
  });
});

describe('Room actions and bookability', () => {
  it('offers the read-only room overview from an explicit action, not the room name', async () => {
    const { fixture, page, http } = await setup();
    expect(page.querySelector('tbody th[scope="row"] button')).toBeNull();
    const view = page.querySelector<HTMLButtonElement>('button[aria-label="resources.roomDetailsTitle: Alfa"]');
    expect(view).not.toBeNull();
    view?.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    http.expectOne('/api/rooms/1/activities').flush([]);
    http.verify();
  });

  it('indicates bookability and combines the booking filter with search and site', async () => {
    const { fixture, page, search } = await setup();
    expect(page.querySelector('tbody .room-bookable-column [aria-label="Kan bookes"]')).not.toBeNull();
    expect(page.querySelector('tbody .room-bookable-column [aria-label="Kan ikke bookes"]')).not.toBeNull();
    const filter = page.querySelector<HTMLInputElement>('.filters input[type="checkbox"]');
    expect(filter).not.toBeNull();
    filter?.click();
    fixture.detectChanges();
    expect(await search('rollespil')).toEqual(['Alfa']);
    selectLabel(fixture, page.querySelector('.filters app-select'), 'Hobro Idrætscenter');
    expect(await search('rollespil')).toEqual([]);
    filter?.click();
    fixture.detectChanges();
    expect(await search('rollespil')).toEqual(['Beta']);
  });
});
