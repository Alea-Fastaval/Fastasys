import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { describe, beforeEach, afterEach, it, expect, vi } from 'vitest';
import { ActivitySummary, RunSummary } from '@shared/types';
import { ActivitiesComponent, filterActivities } from './activities';
import { AuthService } from '@shared/services';
import { Notifications } from '@shared/components/notification/notification';

describe('filterActivities', () => {
  const games: ActivitySummary[] = [
    { id: 1, title: 'Tårn af støv', titleEnglish: 'Tower of dust', type: 'Scenario' },
    { id: 2, title: 'Støvet sti', titleEnglish: 'Dusty trail', type: 'Quest' },
  ];

  it('searches both titles with normalized Danish text and the selected activity type', () => {
    expect(filterActivities(games, ' TÅRN ', null)).toEqual([games[0]]);
    expect(filterActivities(games, 'dust', 'Quest')).toEqual([games[1]]);
    expect(filterActivities(games, 'no hit', null)).toEqual([]);
  });
});

describe('ActivitiesComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ActivitiesComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: 'activities', component: ActivitiesComponent },
          { path: 'runs', loadComponent: () => import('../runs/runs').then(module => module.RunsComponent) },
          {
            path: 'participants',
            loadComponent: () => import('../participants/participants').then(module => module.ParticipantsComponent),
          },
        ]),
      ],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  const render = () => {
    const fixture = TestBed.createComponent(ActivitiesComponent);
    fixture.detectChanges();
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    return fixture;
  };

  it('shows activity names and hides technical IDs in the shared table', async () => {
    const fixture = render();

    const req = httpMock.expectOne('/api/activities');
    expect(req.request.method).toBe('GET');
    req.flush([{ id: 7, title: 'Skjult spil', titleEnglish: 'Hidden game', type: 'Junior' }]);
    fixture.detectChanges();

    await fixture.whenStable();
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(fixture.componentInstance.visibleActivities()).toHaveLength(1);
    expect(host.querySelector('app-table')).not.toBeNull();
    expect(host.querySelector('tbody')?.textContent).toContain('Skjult spil');
    expect(host.querySelector('tbody')?.textContent).toContain('Hidden game');
    expect(host.querySelector('.activity-id')).toBeNull();
    expect(host.querySelector('.activity-name a')?.getAttribute('href')).toBe('/runs?activityId=7');
    expect(host.querySelector('.activity-name small')?.textContent?.trim()).toBe('(Hidden game)');
    expect(host.querySelector('.row-actions a')?.getAttribute('href')).toBe('/activities/7');
    expect(host.querySelector('.row-actions button')).toBeNull();
    expect(host.querySelectorAll('thead th')).toHaveLength(3);
  });

  it('opens the actual Runs page filtered to the clicked activity and retains its separate detail action', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/activities', ActivitiesComponent);
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    httpMock
      .expectOne('/api/activities')
      .flush([{ id: 7, title: '20-Minute City', titleEnglish: '', type: 'Scenario' }]);
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
    const host = harness.routeNativeElement as HTMLElement;
    const link = host.querySelector<HTMLAnchorElement>('.activity-name a');
    expect(link?.textContent).toContain('20-Minute City');
    expect(host.querySelector('.row-actions a')?.getAttribute('href')).toBe('/activities/7');
    link?.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    const run: RunSummary = {
      id: 1,
      activityId: 7,
      activityTitle: '20-Minute City',
      activityType: 'Scenario',
      number: 1,
      startTime: '2027-03-24T09:00:00Z',
      endTime: '2027-03-24T11:00:00Z',
      roomId: 1,
      roomName: 'A1',
      isCancelled: false,
      needsPlayers: false,
      needsGameMasters: false,
    };
    httpMock
      .expectOne('/api/runs')
      .flush([run, { ...run, id: 2, number: 2 }, { ...run, id: 3, activityId: 8, activityTitle: 'Other game' }]);
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(TestBed.inject(Router).url).toBe('/runs?activityId=7');
    expect(
      Array.from(harness.routeNativeElement?.querySelectorAll('tbody tr[data-run-id]') ?? []).map(row =>
        row.getAttribute('data-run-id'),
      ),
    ).toEqual(['1', '2']);
  });

  it('uses different badge colors for board games and scenarios without changing their labels', async () => {
    const fixture = render();
    httpMock.expectOne('/api/activities').flush([
      { id: 1, title: 'Board game', titleEnglish: '', type: 'BoardGame' },
      { id: 2, title: 'Scenario', titleEnglish: '', type: 'Scenario' },
    ]);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('app-badge .primary')?.textContent?.trim()).toBe('activities.types.BoardGame');
    expect(host.querySelector('app-badge .warning')?.textContent?.trim()).toBe('activities.types.Scenario');
  });

  it('shows a useful empty result when there are no activities', async () => {
    const fixture = render();

    httpMock.expectOne('/api/activities').flush([]);
    fixture.detectChanges();

    // Translations are flushed empty, so the pipe renders the key
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('activityLists.noActivities');
  });

  it.each([
    ['activity_view', false],
    ['activity_edit', true],
  ] as const)('matches the create action to %s', (privilege, visible) => {
    TestBed.inject(AuthService).currentUser.set({
      id: 2,
      username: 'helper',
      firstName: 'Test',
      lastName: 'Helper',
      email: '',
      roles: [],
      privileges: [privilege],
    });
    const fixture = render();
    httpMock.expectOne('/api/activities').flush([]);
    fixture.detectChanges();
    expect(!!(fixture.nativeElement as HTMLElement).querySelector('a[href="/activities/new"]')).toBe(visible);
  });

  it('deletes only after confirmation, removes the row and does not replay the success notification on navigation', async () => {
    TestBed.inject(AuthService).currentUser.set({
      id: 2,
      username: 'helper',
      firstName: 'Test',
      lastName: 'Helper',
      email: '',
      roles: [],
      privileges: ['activity_edit'],
    });
    const show = vi.spyOn(TestBed.inject(Notifications), 'show').mockImplementation(() => undefined);
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/activities', ActivitiesComponent);
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    httpMock.expectOne('/api/activities').flush([{ id: 7, title: 'Spil', titleEnglish: 'Game', type: 'Scenario' }]);
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();

    const host = harness.routeNativeElement as HTMLElement;
    host.querySelector<HTMLButtonElement>('.row-actions button')?.click();
    harness.detectChanges();
    httpMock.expectNone('/api/activities/7');
    expect(document.querySelector('.ant-modal-body')?.textContent).toContain('activityLists.confirmDelete');
    document.querySelector<HTMLButtonElement>('.ant-modal-footer button:last-child')?.click();
    const req = httpMock.expectOne('/api/activities/7');
    expect(req.request.method).toBe('DELETE');
    req.flush({});
    expect(component.visibleActivities()).toEqual([]);
    expect(show).toHaveBeenCalledExactlyOnceWith('success', 'activities.messages.deleted', undefined);

    await harness.navigateByUrl('/runs');
    httpMock.expectOne('/api/runs').flush([]);
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('runs.messages.notFound');

    await harness.navigateByUrl('/participants');
    harness.detectChanges();
    await harness.fixture.whenStable();
    httpMock.expectOne('/api/participants/search').flush({ directId: null, rows: [] });
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('participants.allParticipants');

    await harness.navigateByUrl('/activities');
    httpMock.expectOne('/api/activities').flush([]);
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('activityLists.noActivities');
    expect(show).toHaveBeenCalledTimes(1);
  });
});
