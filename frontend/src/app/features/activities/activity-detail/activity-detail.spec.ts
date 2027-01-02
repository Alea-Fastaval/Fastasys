import { setScheduleVisibility } from '../schedule-visibility';
import { By } from '@angular/platform-browser';
import { Select } from '@shared/components';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { describe, beforeEach, afterEach, it, expect, vi } from 'vitest';
import { Activity, ActivitySchedule, Run, ScheduleSignups, SignupPoolRow } from '@shared/types';
import { AuthService, TranslationService } from '@shared/services';
import { ActivityDetailComponent } from './activity-detail';

const activity: Activity = {
  id: 5,
  title: 'Testscenarie',
  titleEnglish: 'Test scenario',
  author: 'Test Forfatter',
  type: 'Scenario',
  descriptionDanish: 'Linje 1\nLinje 2',
  descriptionEnglish: '',
  teaserDanish: '',
  teaserEnglish: '',
  note: '',
  durationHours: 4.5,
  minPlayersPerTeam: 3,
  maxPlayersPerTeam: 5,
  gameMastersPerTeam: 1,
  price: 30,
  maxSignups: 0,
  minAge: 13,
  maxAge: 14,
  canSignUp: true,
  isHidden: false,
  isRoomExclusive: true,
  isTimeExclusive: true,
  isReplayable: false,
  playerLanguage: 'Danish',
  gameMasterLanguage: 'DanishAndEnglish',
  karmaType: 'Big',
  autoSignupCategory: 'Author',
  wordPressId: 0,
  updatedAt: '2026-10-29T08:00:00Z',
};

const emptyRun: Run = {
  id: 20,
  number: 1,
  scheduleId: 9,
  activityId: 5,
  activityTitle: 'Testscenarie',
  startTime: '2027-03-24T09:00:00Z',
  endTime: '2027-03-24T13:00:00Z',
  roomId: 1,
  roomName: 'Lokale 1',
  needsPlayers: true,
  needsGameMasters: true,
  isCancelled: false,
  canUsePlayers: true,
  seats: [],
};

const fullRun: Run = {
  ...emptyRun,
  id: 21,
  number: 2,
  needsGameMasters: false,
  isCancelled: false,
  seats: [{ seatNumber: 1, participantId: 11, participantName: 'Test Spilleder', karma: 0, role: 'GameMaster' }],
};

const schedule: ActivitySchedule = {
  id: 9,
  activityId: 5,
  startTime: '2027-03-24T09:00:00Z',
  endTime: '2027-03-24T13:00:00Z',
  roomId: null,
  roomName: null,
  runs: [emptyRun, fullRun],
  isCancelled: false,
  cancelledAt: null,
};

describe('ActivityDetailComponent', () => {
  let httpMock: HttpTestingController;
  // Whether the user may edit activities and move existing seats
  let mayPlace: boolean;
  let mayPublish: boolean;
  let schedulerOnly: boolean;
  let useRealPrivileges: boolean;

  beforeEach(() => {
    mayPlace = true;
    mayPublish = false;
    schedulerOnly = false;
    useRealPrivileges = false;
    TestBed.configureTestingModule({
      imports: [ActivityDetailComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: '5' }) } } },
      ],
    });

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    vi.restoreAllMocks();
  });

  const render = () => {
    if (!useRealPrivileges) {
      vi.spyOn(TestBed.inject(AuthService), 'hasPrivilege').mockImplementation((...keys: string[]) =>
        keys.includes('programme_publish')
          ? mayPublish
          : keys.includes('activity_view') || (mayPlace && (!schedulerOnly || keys.includes('team_assignment_edit'))),
      );
    }
    const fixture = TestBed.createComponent(ActivityDetailComponent);
    fixture.detectChanges();
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    return fixture;
  };

  function flushArtwork(): void {
    httpMock.expectOne('/api/activities/5/artwork').flush(null, { status: 404, statusText: 'Not Found' });
  }

  // The page loads the schedules and their signup tables together
  const flushSchedules = (schedules: ActivitySchedule[], signups: ScheduleSignups[] = []) => {
    httpMock.expectOne(r => r.url === '/api/activities/5/schedules' && r.method === 'GET').flush(schedules);
    httpMock.expectOne('/api/activities/5/signups').flush(signups);
  };

  const renderLoaded = (schedules: ActivitySchedule[] = [schedule], signups: ScheduleSignups[] = []) => {
    const fixture = render();
    httpMock.expectOne('/api/activities/5').flush(activity);
    flushArtwork();
    flushSchedules(schedules, signups);
    fixture.detectChanges();
    return fixture;
  };

  it('shows plain-text content warnings in the current language, then falls back to the other language', () => {
    const fixture = renderLoaded([], []);
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('.hero-warnings')).toBeNull();
    expect(page.querySelector('.junior-day-config')).toBeNull();

    const language = TestBed.inject(TranslationService).currentLang;
    language.set('en');
    fixture.componentInstance.activity.set({
      ...activity,
      contentWarningsDanish: 'Røg\r\n\r\nPludselige lyde',
      contentWarningsEnglish: '<b>Smoke</b>',
    });
    fixture.detectChanges();
    expect(page.querySelector('.hero-warnings ul')?.getAttribute('lang')).toBe('en');
    expect(page.querySelector('.hero-warnings li')?.textContent).toBe('<b>Smoke</b>');
    expect(page.querySelector('.hero-warnings b')).toBeNull();

    fixture.componentInstance.activity.set({
      ...activity,
      contentWarningsDanish: 'Røg\r\n\r\nPludselige lyde',
      contentWarningsEnglish: '  ',
    });
    fixture.detectChanges();
    expect(page.querySelector('.hero-warnings ul')?.getAttribute('lang')).toBe('da');
    expect(Array.from(page.querySelectorAll('.hero-warnings li'), item => item.textContent)).toEqual([
      'Røg',
      'Pludselige lyde',
    ]);
  });

  it('lets a Holdlægger save just the karma type, without activity edit rights', async () => {
    schedulerOnly = true;
    const fixture = renderLoaded([]);
    expect((fixture.nativeElement as HTMLElement).querySelector('.page-actions')).toBeNull();
    const practical = (fixture.nativeElement as HTMLElement).querySelector('details.practical');
    if (!practical) throw new Error('Missing practical information');
    practical.setAttribute('open', '');
    fixture.detectChanges();
    await fixture.whenStable();
    const select = fixture.debugElement
      .queryAll(By.directive(Select))
      .find(node => node.nativeElement.getAttribute('inputid') === 'activity-detail-karma');
    if (!select) throw new Error('Missing karma selector');
    (select.componentInstance as Select<string>).choose('Small');
    fixture.detectChanges();
    const save = practical.querySelector<HTMLButtonElement>('.karma-editor button');
    if (!save) throw new Error('Missing karma save action');
    save.click();
    const req = httpMock.expectOne('/api/activities/5/karma');
    expect(req.request.method).toBe('PATCH');
    expect(req.request.body).toEqual({ karmaType: 'Small' });
    req.flush({ karmaType: 'Small' });
    flushSchedules([]);
    expect(fixture.componentInstance.activity()?.karmaType).toBe('Small');
  });

  it('offers one Junior day pool and assigns the actual available afternoon team', async () => {
    const row: SignupPoolRow = {
      participantId: 99,
      name: 'Testperson',
      role: 'Player',
      priority: 1,
      karma: 0,
      age: 12,
      language: null,
      activityLanguages: [],
      desiredActivities: 0,
      desiredActivitiesReached: null,
      note: null,
      isOnTeam: false,
      isBusy: true,
      isLocked: false,
      isDoubleBooked: false,
    };
    const afternoon = {
      ...schedule,
      id: 10,
      startTime: '2027-03-24T14:00:00Z',
      endTime: '2027-03-24T16:00:00Z',
      runs: [
        { ...emptyRun, id: 22, scheduleId: 10, startTime: '2027-03-24T14:00:00Z', endTime: '2027-03-24T16:00:00Z' },
      ],
    };
    const pool = [
      { scheduleId: 9, juniorSignupGroupId: 3, signups: [row] },
      { scheduleId: 10, juniorSignupGroupId: 3, signups: [{ ...row, isBusy: false }] },
    ];
    const day = {
      day: '2027-03-24',
      groupId: 3,
      scheduleIds: [9, 10],
      maxPlayerWishes: 12,
      playerWishes: 1,
      canConfigure: true,
      canRemove: false,
    };
    const fixture = render();
    httpMock.expectOne('/api/activities/5').flush({ ...activity, type: 'Junior', juniorSharedSignupPerDay: true });
    flushArtwork();
    httpMock.expectOne('/api/activities/5/junior-signup-groups').flush([day]);
    flushSchedules([schedule, afternoon], pool);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    await fixture.whenStable();
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('.junior-day-config')).toBeNull();
    expect(page.querySelector<HTMLInputElement>('.junior-shared-setting input')?.checked).toBe(true);
    expect(page.querySelectorAll('.junior-day-capacity')).toHaveLength(1);
    expect(page.querySelector('.junior-day-capacity dd')?.textContent).toBe('12');
    expect(component.juniorDayForSchedule(9)).toEqual(day);
    expect(component.juniorDayForSchedule(10)).toBeUndefined();
    expect(component.poolRows(9)).toHaveLength(1);
    expect(component.poolRows(9)[0]?.isBusy).toBe(false);
    expect(component.poolRows(10)).toHaveLength(0);
    expect(component.canDragSeat(9, 99)).toBe(false);
    component.openAssignment(schedule, component.poolRows(9)[0]);
    expect(component.assignmentRuns().map(run => run.id)).toEqual([22]);
    component.confirmAssignment('Player');
    httpMock.expectOne('/api/runs/22/seats').flush(afternoon.runs[0]);
    httpMock.expectOne('/api/activities/5/junior-signup-groups').flush([day]);
    flushSchedules([schedule, afternoon], pool);
    expect(component.assignment()).toBeNull();
    component.changeJuniorSharedSignup(false);
    const save = httpMock.expectOne('/api/activities/5/junior-signup-groups/automatic');
    expect(save.request.body).toEqual({ enabled: false });
    save.flush({ code: 'junior_group_has_wishes_or_seats' }, { status: 409, statusText: 'Conflict' });
    httpMock.expectOne('/api/activities/5/junior-signup-groups').flush([day]);
    expect(component.activity()?.juniorSharedSignupPerDay).toBe(true);
  });

  it('defaults to the first eligible team and Player without changing the saved GM signup', () => {
    const row: SignupPoolRow = {
      participantId: 99,
      name: 'Testperson',
      role: 'GameMaster',
      priority: 1,
      karma: 0,
      age: null,
      language: null,
      activityLanguages: [],
      desiredActivities: 0,
      desiredActivitiesReached: null,
      note: null,
      isOnTeam: false,
      isBusy: false,
      isLocked: false,
      isDoubleBooked: false,
    };
    const pool = [{ scheduleId: 9, signups: [row] }];
    const fixture = renderLoaded([schedule], pool);
    const component = fixture.componentInstance;
    expect(component.signupWishCount(9)).toBe(1);
    expect(component.assignedSeatCount(schedule)).toBe(1);

    component.openAssignment(schedule, row);
    expect(component.assignmentRunId()).toBe(20);
    component.confirmAssignment('Player');
    const request = httpMock.expectOne('/api/runs/20/seats');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      participantId: 99,
      role: 'Player',
      signupRole: 'GameMaster',
      requireEligibleSignup: true,
    });
    request.flush(null, { status: 409, statusText: 'Conflict' });
    expect(component.assignment()).not.toBeNull();
    expect(component.assignmentError()).toBe('activities.detailFlow.assignment.conflict');
    httpMock.expectNone(request => request.method === 'DELETE');

    component.confirmAssignment('Player');
    httpMock.expectOne('/api/runs/20/seats').flush(emptyRun);
    flushSchedules([schedule], pool);
    expect(component.assignment()).toBeNull();
    expect(component.poolRows(9)[0]?.role).toBe('GameMaster');
  });

  it('offers both kinds of team but sends only to the team explicitly selected', async () => {
    const row = signups[0].signups.find(signup => signup.participantId === 30);
    if (!row) throw new Error('Missing unassigned participant');
    const gmTeam: Run = { ...emptyRun, canUsePlayers: false };
    const customSchedule = { ...schedule, runs: [gmTeam, fullRun] };
    const fixture = renderLoaded([customSchedule], signups);
    const component = fixture.componentInstance;

    component.openAssignment(customSchedule, row);
    fixture.detectChanges();
    expect(component.assignmentRuns()).toEqual([gmTeam, fullRun]);
    expect(component.assignmentRunId()).toBe(fullRun.id);
    expect(component.canConfirmAssignment('Player')).toBe(true);
    expect(component.canConfirmAssignment('GameMaster')).toBe(false);
    component.confirmAssignment('GameMaster');
    expect(component.assignmentRunId()).toBe(fullRun.id);
    httpMock.expectNone(request => request.method === 'POST');

    const teamControl = fixture.debugElement
      .queryAll(By.directive(Select))
      .find(element => element.componentInstance.inputId() === 'activity-assignment-team');
    expect(teamControl).toBeDefined();
    teamControl?.triggerEventHandler('ngModelChange', gmTeam.id);
    fixture.detectChanges();
    expect(component.canConfirmAssignment('Player')).toBe(false);
    component.confirmAssignment('Player');
    httpMock.expectNone(request => request.method === 'POST');

    await fixture.whenStable();
    const button = document.querySelector<HTMLButtonElement>('.assignment-role-actions app-button:nth-child(2) button');
    if (!button) throw new Error('Missing game master action');
    expect(button.disabled).toBe(false);
    button.click();
    const req = httpMock.expectOne('/api/runs/20/seats');
    expect(req.request.body).toEqual({
      participantId: row.participantId,
      role: 'GameMaster',
      signupRole: row.role,
      requireEligibleSignup: true,
    });
    req.flush(gmTeam);
    flushSchedules([customSchedule], signups);
  });

  it('selects the first team with a game-master seat when no team accepts players', () => {
    const row = signups[0].signups.find(signup => signup.participantId === 30);
    if (!row) throw new Error('Missing unassigned participant');
    const gmTeam = { ...emptyRun, canUsePlayers: false };
    const customSchedule = { ...schedule, runs: [gmTeam, { ...fullRun, canUsePlayers: false }] };
    const fixture = renderLoaded([customSchedule], signups);
    const component = fixture.componentInstance;

    component.openAssignment(customSchedule, row);
    expect(component.assignmentRunId()).toBe(gmTeam.id);
    expect(component.assignmentRuns()).toEqual([gmTeam]);
    expect(component.canConfirmAssignment('Player')).toBe(false);
    expect(component.canConfirmAssignment('GameMaster')).toBe(true);
  });

  it('makes a roster player a game master without removing their seat', () => {
    const player = { ...fullRun.seats[0], role: 'Player' as const };
    const team = { ...fullRun, seats: [player], needsGameMasters: true };
    const customSchedule = { ...schedule, runs: [team] };
    const fixture = renderLoaded([customSchedule], signups);
    const page = fixture.nativeElement as HTMLElement;
    const promote = page.querySelector<HTMLButtonElement>(
      '[aria-label="activities.detailFlow.assignment.promotePerson"]',
    );
    expect(promote).not.toBeNull();
    promote?.click();

    const req = httpMock.expectOne('/api/runs/21/seats/11/game-master');
    expect(req.request.method).toBe('PUT');
    httpMock.expectNone(request => request.method === 'DELETE');
    const changedTeam = { ...team, seats: [{ ...player, role: 'GameMaster' as const }], needsGameMasters: false };
    req.flush(changedTeam);
    fixture.detectChanges();
    expect(page.querySelector('[aria-label="activities.detailFlow.assignment.promotePerson"]')).toBeNull();
    expect(page.querySelector('.seats tbody')?.textContent).toContain(player.participantName);
    flushSchedules([{ ...customSchedule, runs: [changedTeam] }], signups);
  });

  it.each([1, 2])('confirms a full-team role swap with %i incumbent game master(s)', async count => {
    const player = {
      ...fullRun.seats[0],
      participantId: 99,
      participantName: 'Test Spiller',
      seatNumber: 3,
      role: 'Player' as const,
    };
    const incumbent = fullRun.seats[0];
    const other = { ...incumbent, participantId: 12, participantName: 'Anden Spilleder', seatNumber: 2 };
    const seats = count === 1 ? [incumbent, player] : [incumbent, other, player];
    const team = { ...fullRun, seats };
    const customSchedule = { ...schedule, runs: [team] };
    const fixture = renderLoaded([customSchedule], signups);
    const page = fixture.nativeElement as HTMLElement;
    const promote = page.querySelector<HTMLButtonElement>(
      '[aria-label="activities.detailFlow.assignment.replaceWithPerson"]',
    );
    expect(promote?.disabled).toBe(false);
    promote?.click();
    fixture.detectChanges();
    await fixture.whenStable();
    const modal = document.querySelector<HTMLElement>('.ant-modal');
    if (!modal) throw new Error('Missing replacement dialog');
    const confirm = modal.querySelector<HTMLButtonElement>('button.ant-btn-primary');
    if (!confirm) throw new Error('Missing confirmation action');
    expect(confirm.disabled).toBe(count > 1);
    httpMock.expectNone(request => request.method === 'PUT');

    if (count > 1) {
      const control = fixture.debugElement
        .queryAll(By.directive(Select))
        .find(element => element.componentInstance.inputId() === 'activity-replacement-game-master');
      if (!control) throw new Error('Missing incumbent picker');
      control.triggerEventHandler('ngModelChange', other.participantId);
      fixture.detectChanges();
    }

    confirm.click();
    const req = httpMock.expectOne(request => request.url === '/api/runs/21/seats/99/game-master');
    const selected = count > 1 ? other : incumbent;
    expect(req.request.method).toBe('PUT');
    expect(req.request.params.get('replaceGameMasterId')).toBe(String(selected.participantId));
    const updated = {
      ...team,
      seats: team.seats.map(seat =>
        seat.participantId === selected.participantId
          ? { ...seat, role: 'Player' as const }
          : seat.participantId === player.participantId
            ? { ...seat, role: 'GameMaster' as const }
            : seat,
      ),
    };
    req.flush(updated);
    flushSchedules([{ ...customSchedule, runs: [updated] }], signups);
    expect(fixture.componentInstance.schedules()[0].runs[0].seats).toEqual(updated.seats);
  });

  it('cancels an occurrence and reloads every visible run with updated karma', () => {
    const fixture = renderLoaded();
    fixture.componentInstance.setCancellation(schedule);
    fixture.componentInstance.confirmCancellation();
    const request = httpMock.expectOne('/api/activities/5/schedules/9/cancellation');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ isCancelled: true });
    const updatedRun = { ...fullRun, isCancelled: true, seats: [{ ...fullRun.seats[0], karma: -12 }] };
    const cancelled = { ...schedule, isCancelled: true, cancelledAt: '2026-11-19T12:00:00Z', runs: [updatedRun] };
    request.flush(cancelled);
    flushSchedules([cancelled, { ...schedule, id: 10, runs: [{ ...updatedRun, id: 22, isCancelled: false }] }]);
    expect(fixture.componentInstance.schedules()).toHaveLength(2);
    expect(fixture.componentInstance.schedules()[0].isCancelled).toBe(true);
    expect(
      fixture.componentInstance
        .schedules()
        .flatMap(s => s.runs)
        .flatMap(r => r.seats)
        .map(s => s.karma),
    ).toEqual([-12, -12]);
    expect(fixture.componentInstance.busy()).toBe(false);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('activities.messages.cancelledHelp');
    fixture.componentInstance.openRunForm(cancelled);
    httpMock.expectNone(`/api/runs/schedule/${cancelled.id}/available-rooms`);
    httpMock.expectNone('/api/runs');
  });

  it('hides stale schedules and karma if reloading after cancellation fails', () => {
    const fixture = renderLoaded();
    fixture.componentInstance.setCancellation(schedule);
    fixture.componentInstance.confirmCancellation();
    httpMock.expectOne('/api/activities/5/schedules/9/cancellation').flush({ ...schedule, isCancelled: true });
    httpMock.expectOne('/api/activities/5/schedules').flush({}, { status: 500, statusText: 'Server error' });
    httpMock.expectOne('/api/activities/5/signups').flush([]);
    expect(fixture.componentInstance.schedules()).toEqual([]);
    expect(fixture.componentInstance.message()).toEqual({
      type: 'error',
      key: 'activities.messages.scheduleLoadFailed',
    });
    expect(fixture.componentInstance.busy()).toBe(false);
  });

  it('restores an occurrence and keeps its cancelled state visible when a room conflict is rejected', () => {
    const cancelled = { ...schedule, isCancelled: true };
    const fixture = renderLoaded([cancelled]);
    fixture.componentInstance.setCancellation(cancelled);
    fixture.componentInstance.confirmCancellation();
    const request = httpMock.expectOne('/api/activities/5/schedules/9/cancellation');
    expect(request.request.body).toEqual({ isCancelled: false });
    request.flush({}, { status: 409, statusText: 'Conflict' });
    expect(fixture.componentInstance.schedules()[0].isCancelled).toBe(true);
    expect(fixture.componentInstance.message()?.key).toBe('activities.messages.scheduleRestoreFailed');
    fixture.componentInstance.setCancellation(cancelled);
    fixture.componentInstance.confirmCancellation();
    httpMock.expectOne('/api/activities/5/schedules/9/cancellation').flush(schedule);
    flushSchedules([schedule]);
    expect(fixture.componentInstance.schedules()[0].isCancelled).toBe(false);
  });

  it('does not send a cancellation when edit access is missing', () => {
    mayPlace = false;
    const fixture = renderLoaded();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    fixture.componentInstance.setCancellation(schedule);
    httpMock.expectNone('/api/activities/5/schedules/9/cancellation');
    expect(confirm).not.toHaveBeenCalled();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('activities.cancelSchedule');
  });

  it('does not send a cancellation when confirmation is declined', () => {
    const fixture = renderLoaded();
    fixture.componentInstance.setCancellation(schedule);
    httpMock.expectNone('/api/activities/5/schedules/9/cancellation');
    fixture.componentInstance.dismissCancellation();
    fixture.componentInstance.confirmCancellation();
    httpMock.expectNone('/api/activities/5/schedules/9/cancellation');
  });

  it('loads and shows the activity', async () => {
    const fixture = render();

    httpMock.expectOne('/api/activities/5').flush(activity);
    flushArtwork();
    flushSchedules([]);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const text: string = fixture.nativeElement.textContent;
    expect(text).toContain('Testscenarie');
    expect(text).toContain('activities.types.Scenario');
    const karma = fixture.debugElement
      .queryAll(By.directive(Select))
      .find(node => node.nativeElement.getAttribute('inputid') === 'activity-detail-karma');
    expect((karma?.componentInstance as Select<string> | undefined)?.displayValue()).toBe('Big');
    expect(text).toContain('activities.autoSignupCategories.Author');
    expect(text).toContain('activities.fields.ageMax');
    expect(text).toContain('13–14');
    expect(text).not.toContain('activities.fields.id');
  });

  it('shows the previous system not-found text for an unknown id', () => {
    const fixture = render();

    httpMock
      .expectOne('/api/activities/5')
      .flush({ message: 'Activity not found' }, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    expect(fixture.componentInstance.notFound()).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('activities.messages.notFound');
  });

  it('renders the schedule teams, participants, edit link and accessible headings', () => {
    const fixture = renderLoaded();

    const text: string = fixture.nativeElement.textContent;
    expect(text).toContain('activities.scheduleLegend');
    expect(text).toContain('activities.detailFlow.noRoom');
    expect(text).toContain('runs.runLink');
    expect(text).toContain('Test Spilleder');
    expect(fixture.nativeElement.querySelector('.seats .role app-icon')?.getAttribute('aria-label')).toBe(
      'activities.signups.gameMaster',
    );
    expect(fixture.nativeElement.querySelectorAll('section.run').length).toBe(2);
    // The empty run misses both players and game masters; the other run only players
    const headers = fixture.nativeElement.querySelectorAll('.run-header');
    expect(headers[0].querySelectorAll('app-badge .warning')).toHaveLength(2);
    expect(headers[1].querySelectorAll('app-badge .warning')).toHaveLength(1);
    expect(headers[1].textContent).not.toContain('runs.fields.needsGameMasters');
    expect(headers[0].textContent).not.toContain('activities.yes');
    expect(headers[0].querySelector('.delete-run button')?.getAttribute('aria-label')).toBe('runs.deleteRun');

    const page = fixture.nativeElement as HTMLElement;
    expect(
      [...page.querySelectorAll('.schedule-body .occurrence-panel > legend')].map(legend => legend.textContent?.trim()),
    ).toEqual(['activities.detailFlow.teams', 'activities.detailFlow.signups']);

    const link: HTMLAnchorElement = fixture.nativeElement.querySelector(
      'app-card.schedule .schedule-header app-button.edit-schedule a',
    );
    expect(link.getAttribute('href')).toBe('/activities/5/schedules/9/edit');
    expect(link.textContent).toContain('activities.editDelete');

    const headings = [...page.querySelectorAll('.signup-pool th.icon[tabindex="0"]')];
    expect(headings.map(th => th.getAttribute('aria-label'))).toEqual([
      'activities.signups.karma',
      'activities.signups.age',
      'activities.signups.desiredReached',
      'activities.signups.language',
      'participants.notes.commentNote',
    ]);
  });

  it('puts game masters first with a crown and sorts players alphabetically', () => {
    const seats: Run['seats'] = [
      { seatNumber: 1, participantId: 1, participantName: 'Åse', karma: 0, role: 'Player' },
      { seatNumber: 2, participantId: 2, participantName: 'Zac', karma: 0, role: 'GameMaster' },
      { seatNumber: 3, participantId: 3, participantName: 'Bo', karma: 0, role: 'Player' },
      { seatNumber: 4, participantId: 4, participantName: 'Anne', karma: 0, role: 'Player' },
    ];
    const page = renderLoaded([{ ...schedule, runs: [{ ...fullRun, seats }] }]).nativeElement as HTMLElement;
    expect([...page.querySelectorAll('.seats tbody tr')].map(tr => tr.children[1].textContent?.trim())).toEqual([
      'Zac',
      'Anne',
      'Bo',
      'Åse',
    ]);
    expect(page.querySelector('.seats th.role')?.textContent?.trim()).toBe('');
    expect([...page.querySelectorAll('.seats tbody td.role')].map(td => !!td.querySelector('app-icon'))).toEqual([
      true,
      false,
      false,
      false,
    ]);
  });

  it('creates a team only after a room has been explicitly selected', () => {
    const component = renderLoaded().componentInstance;
    component.openRunForm(schedule);
    httpMock.expectOne('/api/runs/schedule/9/available-rooms').flush([
      { id: 8, name: 'A13', location: 'Gymnasiet' },
      { id: 5, name: 'A15', location: 'Gymnasiet' },
    ]);
    component.createRun();
    httpMock.expectNone('/api/runs');

    component.runRoomId.set(5);
    component.createRun();
    const req = httpMock.expectOne('/api/runs');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ scheduleId: 9, roomId: 5 });
    req.flush({ ...emptyRun, id: 22, number: 3, roomId: 5 });
    flushSchedules([schedule]);

    expect(component.pendingRun()).toBeNull();
    expect(component.message()?.type).toBe('success');
  });

  it('refreshes available rooms after a booking conflict instead of choosing another room', () => {
    const component = renderLoaded().componentInstance;
    component.openRunForm(schedule);
    httpMock.expectOne('/api/runs/schedule/9/available-rooms').flush([{ id: 5, name: 'A15', location: 'Gymnasiet' }]);
    component.runRoomId.set(5);
    component.createRun();
    httpMock.expectOne('/api/runs').flush({ code: 'run_room_unavailable' }, { status: 409, statusText: 'Conflict' });
    httpMock.expectOne('/api/runs/schedule/9/available-rooms').flush([]);
    expect(component.pendingRun()?.id).toBe(9);
    expect(component.runError()).toBe('runs.roomPicker.unavailable');
    expect(component.runRoomId()).toBeNull();
    component.createRun();
    httpMock.expectNone('/api/runs');
  });

  it('ignores a stale list response after dismissing and reopening the same occurrence', () => {
    const component = renderLoaded().componentInstance;
    component.openRunForm(schedule);
    const oldRequest = httpMock.expectOne('/api/runs/schedule/9/available-rooms');
    component.closeRunForm();
    component.openRunForm(schedule);
    httpMock.expectOne('/api/runs/schedule/9/available-rooms').flush([]);
    oldRequest.flush([{ id: 5, name: 'A15', location: 'Gymnasiet' }]);
    expect(component.runRooms()).toEqual([]);
  });

  it('deletes an empty run without asking', () => {
    const fixture = renderLoaded();
    const confirm = vi.spyOn(window, 'confirm');

    fixture.componentInstance.deleteRun(emptyRun);

    const req = httpMock.expectOne(r => r.url === '/api/runs/20' && r.method === 'DELETE');
    expect(req.request.params.get('removeParticipants')).toBe('false');
    req.flush({ message: 'Run deleted successfully' });
    flushSchedules([]);
    expect(confirm).not.toHaveBeenCalled();
    confirm.mockRestore();
  });

  it('asks before deleting a run with participants and then removes them too', () => {
    const fixture = renderLoaded();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);

    fixture.componentInstance.deleteRun(fullRun);

    expect(confirm).toHaveBeenCalledWith('runs.messages.deleteWithParticipants');
    const req = httpMock.expectOne(r => r.url === '/api/runs/21' && r.method === 'DELETE');
    expect(req.request.params.get('removeParticipants')).toBe('true');
    req.flush({ message: 'Run deleted successfully' });
    flushSchedules([]);
    confirm.mockRestore();
  });

  it('keeps a run with participants when the question is declined', () => {
    const fixture = renderLoaded();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);

    fixture.componentInstance.deleteRun(fullRun);

    httpMock.expectNone(r => r.method === 'DELETE');
    confirm.mockRestore();
  });

  it('opens the schedule creation popup from the top toolbar and cancels without saving', async () => {
    const fixture = renderLoaded([]);
    const page: HTMLElement = fixture.nativeElement;
    const toolbar = page.querySelector<HTMLElement>('.page-header');
    const create = toolbar?.querySelector<HTMLButtonElement>('.page-actions button');
    if (!toolbar || !create) throw new Error('Missing activity toolbar or create button');
    expect(toolbar.querySelector('a[href="/activities"]')).not.toBeNull();
    expect(toolbar.querySelector('.page-actions a[href="/activities/5/edit"]')).not.toBeNull();
    expect(page.querySelector('app-card .page-actions')).toBeNull();
    expect(document.querySelector('.ant-modal .schedule-form')).toBeNull();

    create.click();
    httpMock.expectOne('/api/rooms/booking-options').flush([{ id: 4, name: 'Lokale 4', location: 'Gymnasiet' }]);
    fixture.detectChanges();
    await fixture.whenStable();
    const modal = document.querySelector<HTMLElement>('.ant-modal');
    if (!modal) throw new Error('Missing schedule creation modal');
    expect(modal.querySelector('form')).not.toBeNull();
    expect(page.querySelector('app-card form')).toBeNull();
    expect(modal.querySelector('.room-field label')?.textContent?.trim()).toBe('activities.editor.meetingPlace *');
    expect(modal.querySelector('.ant-modal-footer')).toBeNull();
    expect(modal.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(true);
    const cancel = modal.querySelector<HTMLButtonElement>('.form-actions button[type="button"]');
    if (!cancel) throw new Error('Missing modal cancel button');
    cancel.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.scheduleForm()).toBeNull();
    httpMock.expectNone(r => r.url === '/api/activities/5/schedules' && r.method === 'POST');
  });

  it('"Opret afvikling" requires an explicit room and sends the Copenhagen times as UTC', () => {
    const fixture = renderLoaded([]);
    const component = fixture.componentInstance;

    component.openScheduleForm();
    httpMock.expectOne('/api/rooms/booking-options').flush([
      { id: 4, name: 'Mødelokale', location: 'Gymnasiet' },
      { id: 6, name: 'Andet lokale', location: 'Idrætscenteret' },
    ]);
    const form = component.scheduleForm();
    expect(form?.roomId).toBeNull();

    component.scheduleForm.set({ start: '2027-03-24T10:00', end: '2027-03-24T14:00', roomId: 4 });
    component.createSchedule();

    const req = httpMock.expectOne(r => r.url === '/api/activities/5/schedules' && r.method === 'POST');
    expect(req.request.body).toEqual({
      startTime: '2027-03-24T09:00:00.000Z',
      endTime: '2027-03-24T13:00:00.000Z',
      roomId: 4,
    });
    req.flush({ ...schedule, runs: [] });
    flushSchedules([schedule]);

    expect(component.scheduleForm()).toBeNull();
    expect(component.message()).toEqual({ type: 'success', key: 'activities.messages.scheduleCreated' });
  });

  it('defaults both visibility options for a publisher when creating an occurrence', () => {
    mayPublish = true;
    const fixture = renderLoaded([]);
    const component = fixture.componentInstance;
    component.openScheduleForm();
    httpMock.expectOne('/api/rooms/booking-options').flush([{ id: 4, name: 'Lokale 4', location: 'Gymnasiet' }]);
    const form = component.scheduleForm();
    if (!form) throw new Error('Missing occurrence form');
    expect(form.showInSignup).toBe(true);
    expect(form.showInProgramme).toBe(true);
    component.scheduleForm.set({
      ...form,
      start: '2027-03-24T10:00',
      end: '2027-03-24T14:00',
      roomId: 4,
      showInSignup: false,
    });
    component.createSchedule();
    const req = httpMock.expectOne(r => r.url === '/api/activities/5/schedules' && r.method === 'POST');
    expect(req.request.body).toMatchObject({ showInSignup: false, showInProgramme: true });
    req.flush(schedule);
    flushSchedules([schedule]);
  });

  it('creates a deliberately signup-only occurrence without a required meeting room', () => {
    mayPublish = true;
    const fixture = renderLoaded([]);
    const component = fixture.componentInstance;
    component.openScheduleForm();
    httpMock.expectOne('/api/rooms/booking-options').flush([{ id: 4, name: 'Lokale 4', location: 'Gymnasiet' }]);
    const form = component.scheduleForm();
    if (!form) throw new Error('Missing occurrence form');
    form.start = '2027-03-24T10:00';
    form.end = '2027-03-24T12:00';
    form.roomId = 4;
    setScheduleVisibility(form, 'programme', false);
    expect(form.roomId).toBeNull();
    expect(form.signupOnly).toBe(true);
    component.createSchedule();
    const req = httpMock.expectOne(r => r.url === '/api/activities/5/schedules' && r.method === 'POST');
    expect(req.request.body).toMatchObject({ roomId: null, signupOnly: true, showInProgramme: false });
    req.flush({ ...schedule, roomId: null, signupOnly: true, showInProgramme: false });
    flushSchedules([schedule]);
  });

  it('waits for current schedules before allowing cancellation after creating an occurrence', () => {
    const fixture = renderLoaded();
    const component = fixture.componentInstance;
    component.scheduleForm.set({ start: '2027-03-25T10:00', end: '2027-03-25T14:00', roomId: 4 });
    component.createSchedule();
    httpMock
      .expectOne(r => r.url === '/api/activities/5/schedules' && r.method === 'POST')
      .flush({ ...schedule, id: 10 });
    const reload = httpMock.expectOne(r => r.url === '/api/activities/5/schedules' && r.method === 'GET');

    expect(component.busy()).toBe(true);
    component.setCancellation(schedule);
    httpMock.expectNone('/api/activities/5/schedules/9/cancellation');

    reload.flush([schedule]);
    httpMock.expectOne('/api/activities/5/signups').flush([]);
    expect(component.busy()).toBe(false);
    component.setCancellation(schedule);
    component.confirmCancellation();
    httpMock.expectOne('/api/activities/5/schedules/9/cancellation').flush({ ...schedule, isCancelled: true });
    flushSchedules([{ ...schedule, isCancelled: true }]);
    expect(component.schedules()[0].isCancelled).toBe(true);
  });

  it('keeps the form open and shows the reason for conflicting times', () => {
    const fixture = renderLoaded([]);
    const component = fixture.componentInstance;

    component.scheduleForm.set({ start: '2027-03-24T10:00', end: '2027-03-24T14:00', roomId: 4 });
    component.createSchedule();
    httpMock
      .expectOne(r => r.url === '/api/activities/5/schedules' && r.method === 'POST')
      .flush(
        { message: 'The activity already has a schedule with that start and end' },
        { status: 409, statusText: 'Conflict' },
      );

    expect(component.scheduleForm()).not.toBeNull();
    expect(component.message()).toEqual({ type: 'error', key: 'activities.messages.duplicateScheduleTimes' });
  });

  // --- Read-only signups and moving existing seats ---

  const row = (overrides: Partial<SignupPoolRow>): SignupPoolRow => ({
    participantId: 30,
    name: 'Anna Spiller',
    role: 'Player',
    priority: 1,
    karma: 0,
    age: 23,
    language: null,
    activityLanguages: ['Danish'],
    desiredActivities: 0,
    desiredActivitiesReached: null,
    note: null,
    isOnTeam: false,
    isBusy: false,
    isLocked: false,
    isDoubleBooked: false,
    ...overrides,
  });
  const signups: ScheduleSignups[] = [
    {
      scheduleId: 9,
      signups: [
        // Test Spilleder is on run 21 as game master, so the rows are hidden; having a row lets them be dragged off it
        row({ participantId: 11, name: 'Test Spilleder', role: 'GameMaster', priority: 0, isOnTeam: true }),
        row({
          participantId: 30,
          desiredActivities: 2,
          desiredActivitiesReached: false,
          language: 'dk',
          note: 'Glæder mig',
        }),
        row({ participantId: 31, name: 'Bo Optaget', priority: 2, isBusy: true }),
        row({ participantId: 32, name: 'Carl Låst', priority: 3, isLocked: true, isDoubleBooked: true }),
        row({ participantId: 11, name: 'Test Spilleder', priority: 4, isOnTeam: true }),
        row({ participantId: 33, name: 'Dora Spilleder', role: 'GameMaster' }),
      ],
    },
  ];
  const dragEvent = () =>
    ({
      preventDefault: vi.fn(),
      dataTransfer: { setData: vi.fn(), effectAllowed: '', dropEffect: '' },
    }) as unknown as DragEvent;
  const rows = (element: HTMLElement) => [...element.querySelectorAll<HTMLTableRowElement>('.signup-pool tbody tr')];

  it.each([false, true])('shows Holdlægger actions only to holders and disables them in preview (%s)', preview => {
    const auth = TestBed.inject(AuthService);
    const user = {
      id: 7,
      username: 'scheduler',
      email: '',
      firstName: '',
      lastName: '',
      roles: [],
      privileges: ['team_assignment_edit'],
    };
    auth.currentUser.set(user);
    if (preview) {
      auth.accessPreview.set({ ticket: 'preview', actorId: 1, expiresAt: '2027-03-24T10:00:00Z', user });
    }
    useRealPrivileges = true;
    const fixture = renderLoaded([schedule], signups);

    const page = fixture.nativeElement as HTMLElement;
    const selectors = ['.delete-run button', '.seat-action button', '.assignment-action button'];
    for (const selector of selectors) {
      const button = page.querySelector<HTMLButtonElement>(selector);
      expect(button, selector).not.toBeNull();
      expect(button?.disabled, selector).toBe(preview);
    }

    if (preview) {
      const component = fixture.componentInstance;
      component.deleteRun(emptyRun);
      component.removeSeat(fullRun, fullRun.seats[0]);
      const unassigned = component.poolRows(schedule.id).find(signup => signup.participantId === 30);
      if (!unassigned) throw new Error('Missing unassigned participant');
      component.openAssignment(schedule, unassigned);
      expect(component.assignment()).toBeNull();
      httpMock.expectNone(request => request.method !== 'GET');
    }

    const viewer = { ...user, privileges: ['activity_view'] };
    auth.currentUser.set(viewer);
    fixture.detectChanges();
    for (const selector of selectors) {
      expect(page.querySelector(selector), selector).toBeNull();
    }
  });

  it('removes only the selected seat and returns its signup to the unassigned list', () => {
    const fixture = renderLoaded([schedule], signups);
    const page = fixture.nativeElement as HTMLElement;
    const remove = page.querySelector<HTMLButtonElement>('.seats .seat-action button');
    expect(remove?.getAttribute('aria-label')).toBe('activities.detailFlow.assignment.removePerson');
    remove?.click();

    const req = httpMock.expectOne('/api/runs/21/seats/11');
    expect(req.request.method).toBe('DELETE');
    const changedRun = { ...fullRun, seats: [] };
    req.flush(changedRun);
    const refreshedPool = signups.map(group => ({
      ...group,
      signups: group.signups.map(signup => (signup.participantId === 11 ? { ...signup, isOnTeam: false } : signup)),
    }));
    flushSchedules([{ ...schedule, runs: [emptyRun, changedRun] }], refreshedPool);
    fixture.detectChanges();

    expect(page.querySelector('.seats')).toBeNull();
    expect(page.querySelector('.signup-pool')?.textContent).toContain('Test Spilleder');
    expect(fixture.componentInstance.message()?.key).toBe('activities.detailFlow.assignment.removed');
  });

  it('shows the signups of each schedule, without those already on a team', () => {
    const fixture = renderLoaded([schedule], signups);
    const element: HTMLElement = fixture.nativeElement;

    expect(element.querySelector('fieldset.signups legend')?.textContent).toContain('activities.detailFlow.signups');
    const shown = rows(element);
    expect(shown.map(tr => tr.querySelector('td.name')?.textContent?.trim())).toEqual([
      'Anna Spiller',
      'Bo Optaget',
      'Carl Låst',
      'Dora Spilleder',
    ]);
    const anna = shown[0];
    expect(anna.querySelector('a')?.getAttribute('href')).toBe('/participants/30');
    expect(anna.querySelector('.heart .anticon-minus-circle') !== null).toBe(true);
    expect(anna.querySelector('.flag')?.textContent).toBe('DK');
    expect(anna.getAttribute('title')).toContain('participants.notes.commentNote: Glæder mig');
    expect(anna.getAttribute('draggable')).toBeNull();
    expect(element.querySelector('.signup-pool thead app-icon[type="trophy"]')).toBeNull();
    expect(shown[3].querySelector('app-icon[type="trophy"]')).not.toBeNull();
    // Busy: grey and not draggable, with the previous system's title on the name
    expect(shown[1].classList).toContain('busy');
    expect(shown[1].getAttribute('draggable')).toBeNull();
    expect(shown[1].querySelector('a')?.getAttribute('title')).toBe('activities.signups.busy');
    // Activity-locked and double-booked
    expect(shown[2].classList).toContain('locked');
    expect(shown[2].classList).toContain('double-booked');
    expect(shown[2].getAttribute('draggable')).toBeNull();
  });

  it('does not drag signup-table rows onto runs', () => {
    const fixture = renderLoaded([schedule], signups);
    const component = fixture.componentInstance;
    const signup = rows(fixture.nativeElement as HTMLElement)[0];

    signup.dispatchEvent(new Event('dragstart', { bubbles: true }));
    component.dropOnRun(dragEvent(), 9, emptyRun);
    signup.dispatchEvent(new Event('dragend', { bubbles: true }));

    expect(component.dragging()).toBeNull();
    httpMock.expectNone(r => r.url.startsWith('/api/runs'));
  });

  it('moves a participant dragged from one run to another', () => {
    const fixture = renderLoaded([schedule], signups);
    const component = fixture.componentInstance;

    component.startSeatDrag(dragEvent(), 9, fullRun, fullRun.seats[0]);
    component.dropOnRun(dragEvent(), 9, emptyRun);
    component.endDrag();

    httpMock.expectOne(r => r.url === '/api/runs/21/seats/11' && r.method === 'DELETE').flush(fullRun);
    // They keep the role of their seat (agreed 2026-11-14; the previous system gave them the role of their last row: player)
    const req = httpMock.expectOne(r => r.url === '/api/runs/20/seats' && r.method === 'POST');
    expect(req.request.body).toEqual({ participantId: 11, role: 'GameMaster' });
    req.flush(emptyRun);
    flushSchedules([schedule], signups);
  });

  it('takes a participant dragged off a run and dropped elsewhere off the run', () => {
    const fixture = renderLoaded([schedule], signups);
    const component = fixture.componentInstance;

    component.startSeatDrag(dragEvent(), 9, fullRun, fullRun.seats[0]);
    component.endDrag();

    httpMock.expectOne(r => r.url === '/api/runs/21/seats/11' && r.method === 'DELETE').flush(fullRun);
    flushSchedules([schedule], signups);
  });

  it('does not let a seat be dragged without a corresponding signup', () => {
    const fixture = renderLoaded([schedule], signups);
    expect(fixture.componentInstance.canDragSeat(9, 99)).toBe(false);
  });

  it("doesn't take a drop on another schedule's run", () => {
    const fixture = renderLoaded([schedule], signups);
    const component = fixture.componentInstance;

    component.startSeatDrag(dragEvent(), 9, fullRun, fullRun.seats[0]);
    const over = dragEvent();
    component.dragOverRun(over, 10, { ...emptyRun, id: 40, scheduleId: 10 });

    expect(over.preventDefault).not.toHaveBeenCalled();
    expect(component.hoveredRunId()).toBeNull();
  });

  it('flashes the seat red when moving it is refused', () => {
    vi.useFakeTimers();
    const fixture = renderLoaded([schedule], signups);
    const component = fixture.componentInstance;

    component.startSeatDrag(dragEvent(), 9, fullRun, fullRun.seats[0]);
    component.dropOnRun(dragEvent(), 9, emptyRun);
    httpMock
      .expectOne(r => r.url === '/api/runs/21/seats/11' && r.method === 'DELETE')
      .flush({ message: 'The seat cannot be moved' }, { status: 409, statusText: 'Conflict' });
    httpMock.expectNone(r => r.url === '/api/runs/20/seats');

    expect(component.isFailed(9, 11)).toBe(true);
    flushSchedules([schedule], signups);
    vi.advanceTimersByTime(700);
    expect(component.isFailed(9, 11)).toBe(false);
    vi.useRealTimers();
  });

  it('lets only users who may edit activities drag', () => {
    mayPlace = false;
    const fixture = renderLoaded([schedule], signups);

    expect(rows(fixture.nativeElement as HTMLElement)[0].getAttribute('draggable')).toBeNull();
    expect(fixture.componentInstance.canDragSeat(9, 11)).toBe(false);
  });
});
