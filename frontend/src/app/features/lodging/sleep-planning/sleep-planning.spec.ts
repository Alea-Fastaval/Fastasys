import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Notifications } from '@shared/components';
import { AuthService, TranslationService } from '@shared/services';
import { choiceToAssignment, LodgingSnapshot, nightsWithCompany, projectCapacity } from './sleep-planning-model';
import { SleepPlanningStatus } from './sleep-planning-status';
import { SleepPlanningComponent } from './sleep-planning';

const friday = '2027-03-26';
const saturday = '2027-03-27';
const sunday = '2027-03-28';
const rooms = [
  { id: 1, name: 'Hal 1', location: 'Hobro', capacity: 4, roomType: 'regular', isDefault: true },
  { id: 2, name: 'Stille A', location: 'Gymnasiet', capacity: 1, roomType: 'sober' },
];
const participants = [
  {
    id: 23,
    name: 'Fiktiv Freja',
    age: 24,
    requestedNights: [friday],
    preferredRoomTypes: ['sober'],
    groupId: 7,
    notes: 'Eksempel på overnatningsnote',
    signupNote: 'Eksempel på generel note',
  },
  {
    id: 587,
    name: 'Fiktiv Kasper',
    age: 28,
    requestedNights: [friday, saturday],
    preferredRoomTypes: ['sober'],
    groupId: 7,
  },
  {
    id: 601,
    name: 'Fiktiv Signe',
    age: 17,
    requestedNights: [friday],
    preferredRoomTypes: ['regular'],
    groupId: null,
  },
];
const snapshot: LodgingSnapshot = {
  nights: [friday, saturday],
  rooms,
  participants,
  assignments: [choiceToAssignment(23, friday, 2)],
  conflicts: [],
};

describe('lodging capacity projection', () => {
  it('reserves one place per participant per night and blocks only new over-capacity', () => {
    const changes = [choiceToAssignment(587, friday, 2), choiceToAssignment(587, saturday, 2)];
    const rows = projectCapacity(snapshot, changes);
    expect(rows.filter(row => row.blocking).map(row => [row.room.id, row.date, row.remaining])).toEqual([
      [2, friday, -1],
    ]);
    expect(rows.find(row => row.room.id === 2 && row.date === saturday)).toMatchObject({
      remaining: 0,
      proposed: 1,
      blocking: false,
    });
  });

  it('permits a repair of an already saved capacity conflict without hiding the persisted warning', () => {
    const over: LodgingSnapshot = {
      ...snapshot,
      assignments: [...snapshot.assignments, choiceToAssignment(587, friday, 2), choiceToAssignment(601, friday, 2)],
    };
    const result = projectCapacity(over, [choiceToAssignment(23, friday, 1)]);
    expect(result.find(row => row.room.id === 2 && row.date === friday)).toMatchObject({
      saved: 3,
      proposed: 2,
      delta: -1,
      blocking: false,
    });
    expect(result.find(row => row.room.id === 1 && row.date === friday)).toMatchObject({ proposed: 1, delta: 1 });
  });

  it('blocks new arrivals in a still-overfull room even when the occupancy has fallen', () => {
    const over: LodgingSnapshot = {
      ...snapshot,
      assignments: [...snapshot.assignments, choiceToAssignment(587, friday, 2), choiceToAssignment(601, friday, 2)],
    };
    const result = projectCapacity(over, [
      choiceToAssignment(23, friday, 1),
      choiceToAssignment(587, friday, 1),
      choiceToAssignment(602, friday, 2),
    ]);
    expect(result.find(row => row.room.id === 2 && row.date === friday)).toMatchObject({
      remaining: -1,
      delta: -1,
      blocking: true,
    });
  });

  it('defines shared nights only where two group members requested the night', () => {
    expect(nightsWithCompany(participants.slice(0, 2), [friday, saturday])).toEqual([friday]);
  });
});

describe('SleepPlanningComponent', () => {
  let http: HttpTestingController;
  let editor: boolean;
  let params: ReturnType<typeof convertToParamMap>;
  const preview = signal<object | null>(null);

  beforeEach(() => {
    editor = true;
    preview.set(null);
    params = convertToParamMap({});
  });

  function setup() {
    TestBed.configureTestingModule({
      imports: [SleepPlanningComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { queryParamMap: of(params), snapshot: { queryParamMap: params } } },
        { provide: AuthService, useValue: { hasPrivilege: () => editor, accessPreview: preview } },
        { provide: TranslationService, useValue: { currentLang: signal('da') } },
        { provide: Notifications, useValue: { success: vi.fn() } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(SleepPlanningComponent);
    fixture.detectChanges();
    return fixture;
  }

  it('shows dynamic capacity, opens the conflict queue, and updates the persisted badge', () => {
    params = convertToParamMap({ conflicts: '1' });
    const fixture = setup();
    http.expectOne('/api/lodging').flush({
      ...snapshot,
      assignments: [...snapshot.assignments, choiceToAssignment(587, friday, 2)],
      conflicts: [{ roomId: 2, date: friday, capacity: 1, assigned: 2, over: 1 }],
    });
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect([...host.querySelectorAll('.capacity-card h3')].map(e => e.textContent?.trim())).toEqual([
      'Hal 1',
      'Stille A',
    ]);
    expect(host.querySelector('.conflict-list')?.textContent).toContain('1 over kapacitet');
    expect(host.querySelector('.table-wrap')?.textContent).toContain('Fiktiv Kasper');
    expect(host.querySelector('.table-wrap')?.textContent).not.toContain('Fiktiv Signe');
    expect(TestBed.inject(SleepPlanningStatus).conflictCount()).toBe(1);
    for (const asset of http.match(request => request.url.startsWith('assets/'))) asset.flush('<svg></svg>');
    http.verify();
  });

  it('lists the final day for statistics even when it is unavailable in the planner, with a separate Max column', () => {
    params = convertToParamMap({ tab: 'stats' });
    const fixture = setup();
    http.expectOne('/api/lodging').flush({
      ...snapshot,
      statisticsNights: [friday, saturday, sunday],
      rooms: [rooms[0], { ...rooms[1], capacity: 0 }],
    });
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    const headers = [...host.querySelectorAll('.table-wrap thead th')].map(cell => cell.textContent?.trim());
    expect(headers).toHaveLength(5);
    expect(headers.slice(0, 2)).toEqual(['Sovesal', 'Max']);
    expect(headers[4]).toMatch(/^søn.*28/i);
    const rows = [...host.querySelectorAll('.table-wrap tbody tr')];
    expect([...rows[0].querySelectorAll('th, td')].map(cell => cell.textContent?.trim())).toEqual([
      'Hal 1',
      '4',
      '0 tildelt · 4 ledige',
      '0 tildelt · 4 ledige',
      '0 tildelt · 4 ledige',
    ]);
    expect(rows[1].querySelector('.capacity-max')?.textContent?.trim()).toBe('0');
    expect(host.querySelector('.night-selector')?.textContent).not.toMatch(/søn/i);
    expect(host.querySelector('.filter-row')).toBeNull();
    for (const asset of http.match(request => request.url.startsWith('assets/'))) asset.flush('<svg></svg>');
    http.verify();
  });

  it('counts explicit final-night assignments with normal availability in statistics', () => {
    params = convertToParamMap({ tab: 'stats' });
    const fixture = setup();
    http.expectOne('/api/lodging').flush({
      ...snapshot,
      nights: [friday, saturday, sunday],
      statisticsNights: [friday, saturday, sunday],
      assignments: [...snapshot.assignments, choiceToAssignment(23, sunday, 1)],
    });
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('.table-wrap tbody tr td:last-child')?.textContent?.trim()).toBe('1 tildelt · 3 ledige');
    expect(host.querySelector('.night-selector')?.textContent).toMatch(/søn/i);
    for (const asset of http.match(request => request.url.startsWith('assets/'))) asset.flush('<svg></svg>');
    http.verify();
  });

  it('totals saved room assignments and maximum capacity across Wednesday–Sunday without counting drafts', () => {
    const wednesday = '2027-03-24';
    const thursday = '2027-03-25';
    params = convertToParamMap({ tab: 'stats' });
    const fixture = setup();
    http.expectOne('/api/lodging').flush({
      ...snapshot,
      nights: [wednesday, thursday, friday, saturday],
      statisticsNights: [wednesday, thursday, friday, saturday, sunday],
      rooms: [...rooms, { id: 3, name: 'Lukket sal', location: 'Hobro', capacity: 0 }],
      assignments: [...snapshot.assignments, choiceToAssignment(601, friday, 1)],
    });
    fixture.detectChanges();
    const handler = fixture.componentInstance as unknown as {
      setNight(participant: (typeof participants)[number], date: string, value: number): void;
      selectedDate: { set(date: string): void };
    };
    handler.selectedDate.set(saturday);
    handler.setNight(participants[1], saturday, 2);
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelectorAll('.table-wrap thead th')).toHaveLength(7);
    expect(host.querySelector('.table-wrap thead th:last-child')?.textContent?.trim()).toMatch(/^søn/i);
    const rows = [...host.querySelectorAll('.table-wrap tbody tr')];
    expect(rows).toHaveLength(4);
    expect(rows[2].querySelector('.capacity-max')?.textContent?.trim()).toBe('0');
    expect(rows[1].querySelectorAll('td')[4].textContent?.trim()).toBe('0 tildelt · 1 ledige');
    expect(host.querySelector('.capacity-grid')?.textContent).toContain('Kladde: +1');
    expect([...rows[3].querySelectorAll('th, td')].map(cell => cell.textContent?.trim())).toEqual([
      'I alt',
      '5',
      '0 tildelt',
      '0 tildelt',
      '2 tildelt',
      '0 tildelt',
      '0 tildelt',
    ]);
    for (const asset of http.match(request => request.url.startsWith('assets/'))) asset.flush('<svg></svg>');
    http.verify();
  });

  it('does not render editing controls in a user access preview', () => {
    preview.set({ actor: 'admin' });
    const fixture = setup();
    http.expectOne('/api/lodging').flush(snapshot);
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('Du har læseadgang');
    expect(host.querySelector('.table-wrap app-select')).toBeNull();
    expect(host.querySelector('.page-heading')?.textContent).not.toContain('Tildel almindelig sovesal');
    for (const asset of http.match(request => request.url.startsWith('assets/'))) asset.flush('<svg></svg>');
    http.verify();
  });

  it('offers the ordinary hall as a marked manual choice outside wishes, but not for under-15s', () => {
    const fixture = setup();
    http.expectOne('/api/lodging').flush(snapshot);
    fixture.detectChanges();
    const handler = fixture.componentInstance as unknown as {
      roomOptions(people: (typeof participants)[number][], dates: string[]): { value: number; label: string }[];
    };
    const adult = participants[0];
    const adultOptions = handler.roomOptions([adult], [friday]);
    expect(adultOptions.find(item => item.value === 1)?.label).toContain('Ikke ønsket');
    expect(adultOptions.findIndex(item => item.value === 2)).toBeLessThan(
      adultOptions.findIndex(item => item.value === 1),
    );
    expect(handler.roomOptions([{ ...adult, age: 14 }], [friday])).not.toContainEqual(
      expect.objectContaining({ value: 1 }),
    );
    for (const asset of http.match(request => request.url.startsWith('assets/'))) asset.flush('<svg></svg>');
    http.verify();
  });

  it('rejects a draft that overfills a room on a night outside the current view', () => {
    const fixture = setup();
    http.expectOne('/api/lodging').flush(snapshot);
    fixture.detectChanges();
    const person = participants[1];
    // Access through a typed test interface to exercise the exact handlers used by the drawer.
    const handler = fixture.componentInstance as unknown as {
      setNight(participant: typeof person, date: string, value: number): void;
      save(): void;
      selectedDate: { set(date: string): void };
    };
    handler.selectedDate.set(saturday);
    handler.setNight(person, friday, 2);
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('.draft-error')?.textContent).toContain('Stille A');
    expect(TestBed.inject(SleepPlanningStatus).conflictCount()).toBe(0);
    handler.save();
    http.expectNone(request => request.method !== 'GET');
    for (const asset of http.match(request => request.url.startsWith('assets/'))) asset.flush('<svg></svg>');
    http.verify();
  });

  it('persists a legal change only on save and retains the draft on a concurrent conflict', () => {
    const fixture = setup();
    http.expectOne('/api/lodging').flush(snapshot);
    fixture.detectChanges();
    const person = participants[1];
    const handler = fixture.componentInstance as unknown as {
      setNight(participant: typeof person, date: string, value: number): void;
      save(): void;
    };
    handler.setNight(person, saturday, 2);
    http.expectNone(request => request.method !== 'GET');
    handler.save();
    const write = http.expectOne({ method: 'PUT', url: '/api/lodging/assignments' });
    expect(write.request.body).toEqual({ changes: [choiceToAssignment(587, saturday, 2)] });
    write.flush(
      { code: 'capacity_conflict', conflicts: [{ roomId: 2, date: saturday, capacity: 1, assigned: 2, over: 1 }] },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('.draft-bar')?.textContent).toContain('1 ændringer i kladde');
    expect(host.textContent).toContain('Kapaciteten er ændret');
    for (const asset of http.match(request => request.url.startsWith('assets/'))) asset.flush('<svg></svg>');
    http.verify();
  });
});
