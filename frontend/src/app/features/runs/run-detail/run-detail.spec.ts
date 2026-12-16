import { Notifications } from '@shared/components';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { describe, beforeEach, afterEach, it, expect, vi } from 'vitest';
import { AuthService } from '@shared/services';
import { Run } from '@shared/types';
import { RunDetailComponent } from './run-detail';

const run: Run = {
  id: 7,
  number: 2,
  scheduleId: 4,
  activityId: 5,
  activityTitle: 'Testscenarie',
  startTime: '2027-03-24T09:00:00Z',
  endTime: '2027-03-24T13:00:00Z',
  roomId: 1,
  roomName: 'Lokale 1',
  needsPlayers: true,
  needsGameMasters: false,
  isCancelled: false,
  canUsePlayers: true,
  seats: [
    { seatNumber: 1, participantId: 11, participantName: 'Test Spilleder', karma: 0, role: 'GameMaster' },
    { seatNumber: 2, participantId: 12, participantName: 'Test Spiller', karma: 0, role: 'Player' },
  ],
};

describe('RunDetailComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [RunDetailComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: '7' }) } } },
      ],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).currentUser.set({
      id: 2,
      username: 'helper',
      firstName: 'Test',
      lastName: 'Helper',
      email: '',
      roles: [],
      privileges: ['activity_edit', 'team_assignment_edit'],
    });
  });

  afterEach(() => {
    httpMock.verify();
  });

  const render = (data: Run = run) => {
    const fixture = TestBed.createComponent(RunDetailComponent);
    fixture.detectChanges();
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    httpMock.expectOne('/api/runs/7').flush(data);
    fixture.detectChanges();
    return fixture;
  };

  it('shows id, number, activity, time, room and what the run is missing', () => {
    const fixture = render();

    const text: string = fixture.nativeElement.textContent;
    expect(text).toContain('Testscenarie');
    expect(text).toContain('common.weekdays.Wednesday 10:00-14:00');
    expect(text).toContain('Lokale 1');
    const element = fixture.nativeElement as HTMLElement;
    const missing = Array.from(element.querySelectorAll('dd.missing')).map(dd => dd.textContent?.trim());
    expect(missing).toEqual(['activities.yes']);
  });

  it('lists the participants with id, name, zero karma and their role', () => {
    const fixture = render();

    const element = fixture.nativeElement as HTMLElement;
    const rows = Array.from(element.querySelectorAll('.seats-table tbody tr')).map(tr =>
      Array.from(tr.querySelectorAll('td'))
        .slice(0, 4)
        .map(td => td.textContent?.trim()),
    );
    expect(rows).toEqual([
      ['11', 'Test Spilleder', '0', 'runs.roles.GameMaster'],
      ['12', 'Test Spiller', '0', 'runs.roles.Player'],
    ]);
    expect(element.querySelector('th.karma app-icon')?.getAttribute('type')).toBe('dashboard');
    expect(element.querySelector('th.karma')?.getAttribute('aria-label')).toBe('runs.fields.karma');
    expect(element.querySelector('a[href*="karma"]')).toBeNull();
  });

  it('shows negative karma as plain numbers without participant karma links', () => {
    const fixture = render({
      ...run,
      seats: run.seats.map((seat, index) => ({ ...seat, karma: index === 0 ? -27 : -42 })),
    });
    const element = fixture.nativeElement as HTMLElement;
    expect(Array.from(element.querySelectorAll('td.karma')).map(cell => cell.textContent?.trim())).toEqual([
      '-27',
      '-42',
    ]);
    expect(element.querySelector('a[href*="karma"]')).toBeNull();
  });

  it('only offers the roles the run has room for, like the previous system', () => {
    const fixture = render();
    const component = fixture.componentInstance;

    expect(component.canAdd(run, 'Player')).toBe(true);
    expect(component.canAdd(run, 'GameMaster')).toBe(false);
    expect(component.canAdd({ ...run, canUsePlayers: false, needsGameMasters: true }, 'Player')).toBe(false);
    expect(component.canAdd({ ...run, canUsePlayers: false, needsGameMasters: true }, 'GameMaster')).toBe(true);
  });

  it('shows retained seats on a cancelled occurrence without offering new allocations', () => {
    const cancelled = { ...run, isCancelled: true };
    const fixture = render(cancelled);
    const component = fixture.componentInstance;
    expect(fixture.nativeElement.textContent).toContain('activities.messages.cancelledHelp');
    expect((fixture.nativeElement as HTMLElement).querySelector('.add-participant')).toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelectorAll('.seats-table tbody tr')).toHaveLength(2);
    expect(component.canAdd(cancelled, 'Player')).toBe(false);
    component.participantId = 99;
    component.role = 'Player';
    component.create();
    httpMock.expectNone('/api/runs/7/seats');
  });

  it('does not expose mutations to a viewer', () => {
    TestBed.inject(AuthService).currentUser.update(user => user && { ...user, privileges: ['activity_view'] });
    const fixture = render();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('.add-participant')).toBeNull();
    expect(element.querySelector('.edit-link')).toBeNull();
    expect(element.textContent).not.toContain('runs.buttons.remove');
    const component = fixture.componentInstance;
    component.participantId = 99;
    component.role = 'Player';
    component.create();
    component.delete(11);
    httpMock.expectNone(request => request.url.includes('/seats'));
  });

  it('adds a participant and shows the updated run', () => {
    const fixture = render();
    const component = fixture.componentInstance;

    component.participantId = 13;
    component.role = 'Player';
    component.create();

    const req = httpMock.expectOne('/api/runs/7/seats');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ participantId: 13, role: 'Player' });
    const updated: Run = {
      ...run,
      seats: [
        ...run.seats,
        { seatNumber: 3, participantId: 13, participantName: 'Ny Deltager', karma: 0, role: 'Player' },
      ],
    };
    req.flush(updated);

    expect(component.run()).toEqual(updated);
    expect(component.participantId).toBeNull();
    expect(component.role).toBeNull();
    expect(component.busy()).toBe(false);
  });

  it('shows an error when the participant cannot be added', () => {
    const fixture = render();
    const notify = vi.spyOn(TestBed.inject(Notifications), 'showTranslated').mockImplementation(() => undefined);
    const component = fixture.componentInstance;

    component.participantId = 13;
    component.role = 'GameMaster';
    component.create();
    httpMock.expectOne('/api/runs/7/seats').flush({ message: 'full' }, { status: 409, statusText: 'Conflict' });

    expect(notify).toHaveBeenCalledOnce();
    expect(notify).toHaveBeenCalledWith('error', 'runs.messages.participantAddFailed');
    expect(component.run()).toEqual(run);
  });

  it('removes a participant', () => {
    const fixture = render();
    const component = fixture.componentInstance;

    component.delete(12);

    const req = httpMock.expectOne('/api/runs/7/seats/12');
    expect(req.request.method).toBe('DELETE');
    req.flush({ ...run, seats: [run.seats[0]] });

    expect(component.run()?.seats.map(s => s.participantId)).toEqual([11]);
  });

  it('shows the previous system not-found text for an unknown id', () => {
    const fixture = TestBed.createComponent(RunDetailComponent);
    fixture.detectChanges();
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));

    httpMock.expectOne('/api/runs/7').flush({ message: 'Run not found' }, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    expect(fixture.componentInstance.notFound()).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('runs.messages.notFound');
  });
});
