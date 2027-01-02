import '@angular/compiler';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { routes } from '../../app.routes';
import { LoginComponent } from '../login/login';
import { DashboardComponent, DashboardData } from './dashboard';
import {
  DashboardLiveEvent,
  DashboardLiveService,
  DashboardLiveStatus,
} from '../../shared/services/dashboard-live.service';
import { Subject } from 'rxjs';
import { AuthService } from '@shared/services';
import { HubConnection, HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr';

const emptyStats: DashboardData = {
  registrations: {
    total: 0,
    last24Hours: 0,
    last7Days: 0,
    byDay: [],
    byCategory: [],
    ageReferenceDate: '2027-03-24',
    ageBands: [0, 0, 0, 0, 0, 0],
    unknownAge: 0,
    averageAge: null,
  },
  checkIns: { total: 0, last24Hours: 0, last72Hours: 0, noShows: null },
  wear: [{ id: 1, name: 'Hoodie', nameEnglish: null, size: 'L', ordered: 0 }],
  food: [],
};

describe('Dashboard', () => {
  let http: HttpTestingController;
  let live: Subject<DashboardLiveEvent>;
  const token = () => `header.${btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 3600 }))}.signature`;

  beforeEach(() => {
    live = new Subject<DashboardLiveEvent>();
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: DashboardLiveService, useValue: { events: live } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it.each([
    { destination: '/', dataUrl: '/api/dashboard', data: emptyStats, loginUrl: '/login' },
    {
      destination: '/resources/rooms?view=list',
      dataUrl: '/api/rooms',
      data: [],
      loginUrl: '/login?returnUrl=%2Fresources%2Frooms%3Fview%3Dlist',
    },
  ])('lands on $destination after signing in', async ({ destination, dataUrl, data, loginUrl }) => {
    const harness = await RouterTestingHarness.create();
    const login = await harness.navigateByUrl(destination, LoginComponent);
    http.expectOne('/assets/i18n/en.json').flush({});
    const router = TestBed.inject(Router);
    expect(router.url).toBe(loginUrl);

    login.username = 'staff';
    login.password = 'test-password';
    login.onSubmit();
    http
      .expectOne('/api/auth/login')
      .flush({ token: token(), user: { username: 'staff', roles: [], privileges: ['room_view'] } });
    (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({ roles: [], privileges: ['room_view'] });

    await vi.waitFor(() => expect(router.url).toBe(destination));
    harness.detectChanges();
    http.expectOne(dataUrl).flush(data);
    if (dataUrl === '/api/rooms') {
      http.expectOne('/api/room-maps').flush([]);
      http.expectOne('/api/room-attributes').flush([]);
    }
  });

  it('distinguishes loading, failure, zero and unavailable figures', async () => {
    localStorage.setItem('fastasys_auth_token', token());
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/', DashboardComponent);
    (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({});
    const dashboard = await navigation;
    http.expectOne('/assets/i18n/en.json').flush({});
    harness.detectChanges();
    const page = harness.routeNativeElement;
    expect(page?.querySelector('[role="status"]')?.textContent).toContain('dashboard.loading');

    http.expectOne('/api/dashboard').flush(null, { status: 500, statusText: 'Server error' });
    harness.detectChanges();
    expect(page?.querySelector('[role="alert"]')?.textContent).toContain('dashboard.loadFailed');

    dashboard.load();
    http.expectOne('/api/dashboard').flush(emptyStats);
    harness.detectChanges();
    expect(page?.querySelectorAll('h2')).toHaveLength(6);
    expect(page?.querySelector('.totals dd')?.textContent?.trim()).toBe('0');
    expect(page?.querySelector('.orders td')?.textContent?.trim()).toBe('0');
    expect(page?.querySelector('.orders [aria-label="dashboard.unavailable"]')?.textContent?.trim()).toBe('—');
    expect(page?.textContent).toContain('dashboard.ticketsUnavailable');
    expect(page?.textContent).toContain('dashboard.referralsUnavailable');
    expect(page?.textContent).toContain('dashboard.noShowsUnavailable');

    dashboard.load();
    http.expectOne('/api/dashboard').flush({ ...emptyStats, checkIns: { ...emptyStats.checkIns, noShows: 0 } });
    harness.detectChanges();
    expect(page?.textContent).not.toContain('dashboard.noShowsUnavailable');
    expect(page?.querySelector('.breakdown')?.textContent).toBeDefined();
    const label = [...(page?.querySelectorAll('dt') ?? [])].find(dt => dt.textContent?.trim() === 'dashboard.noShows');
    expect(label?.nextElementSibling?.textContent?.trim()).toBe('0');
  });

  it('refetches after subscribing and committed notifications without discarding an in-flight snapshot, then recovers after disconnect', async () => {
    localStorage.setItem('fastasys_auth_token', token());
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/', DashboardComponent);
    (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({});
    const dashboard = await navigation;
    http.expectOne('/assets/i18n/en.json').flush({});
    http.expectOne('/api/dashboard').flush(emptyStats);
    live.next('connected');
    (await vi.waitFor(() => http.expectOne('/api/dashboard'))).flush(emptyStats);
    expect(dashboard.liveConnected()).toBe(true);
    expect(TestBed.inject(DashboardLiveStatus).state()).toBe('live');
    harness.detectChanges();
    expect(harness.routeNativeElement?.querySelector('.dashboard-stale-message')).toBeNull();
    dashboard.load();
    const staleRequest = http.expectOne('/api/dashboard');
    live.next('changed');
    live.next('changed');
    await new Promise(resolve => setTimeout(resolve, 250));
    expect(staleRequest.cancelled).toBe(false);
    staleRequest.flush(emptyStats);
    http.expectOne('/api/dashboard').flush({
      ...emptyStats,
      checkIns: { ...emptyStats.checkIns, total: 1 },
      wear: [{ ...emptyStats.wear[0], ordered: 3, handedOut: 2 }],
    });
    harness.detectChanges();
    expect(harness.routeNativeElement?.querySelector('.orders td:last-child')?.textContent?.trim()).toBe('2');
    expect(harness.routeNativeElement?.textContent).not.toContain('dashboard.refresh');
    expect(dashboard.data()?.checkIns.total).toBe(1);
    live.next('unavailable');
    expect(dashboard.liveConnected()).toBe(false);
    expect(TestBed.inject(DashboardLiveStatus).state()).toBe('reconnecting');
    harness.detectChanges();
    expect(harness.routeNativeElement?.querySelector('.dashboard-stale-message')?.textContent).toContain(
      'dashboard.liveUnavailable',
    );
    window.dispatchEvent(new Event('focus'));
    (await vi.waitFor(() => http.expectOne('/api/dashboard'))).flush({
      ...emptyStats,
      checkIns: { ...emptyStats.checkIns, total: 2 },
    });
    expect(dashboard.data()?.checkIns.total).toBe(2);
    dashboard.load();
    const startedBeforeReconnect = http.expectOne('/api/dashboard');
    live.next('connected');
    const status = TestBed.inject(DashboardLiveStatus);
    expect(status.state()).toBe('reconnecting');
    await new Promise(resolve => setTimeout(resolve, 250));
    startedBeforeReconnect.flush(emptyStats);
    expect(status.state()).toBe('reconnecting');
    const fresh = http.expectOne('/api/dashboard');
    fresh.flush(null, { status: 500, statusText: 'Server error' });
    expect(status.state()).toBe('stale');
    dashboard.load();
    http.expectOne('/api/dashboard').flush(emptyStats);
    expect(status.state()).toBe('live');
    expect(dashboard.data()?.checkIns.total).toBe(0);
    harness.detectChanges();
    expect(harness.routeNativeElement?.querySelector('.dashboard-stale-message')).toBeNull();
    harness.fixture.destroy();
    expect(TestBed.inject(DashboardLiveStatus).state()).toBe('inactive');
  });

  it('times out a stalled live refresh, then consumes a pending invalidation', async () => {
    localStorage.setItem('fastasys_auth_token', token());
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/', DashboardComponent);
    (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({});
    const dashboard = await navigation;
    http.expectOne('/assets/i18n/en.json').flush({});
    http.expectOne('/api/dashboard').flush(emptyStats);
    vi.useFakeTimers();
    try {
      dashboard.load();
      const stalled = http.expectOne('/api/dashboard');
      live.next('changed');
      await vi.advanceTimersByTimeAsync(200);
      await vi.advanceTimersByTimeAsync(20000);
      expect(stalled.cancelled).toBe(true);
      expect(dashboard.data()).toEqual(emptyStats);
      expect(dashboard.stale()).toBe(true);
      http.expectOne('/api/dashboard').flush({ ...emptyStats, checkIns: { ...emptyStats.checkIns, total: 7 } });
      expect(dashboard.data()?.checkIns.total).toBe(7);
      expect(dashboard.stale()).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });

  it('clears the snapshot and cancels old account requests on identity change', async () => {
    localStorage.setItem('fastasys_auth_token', token());
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/', DashboardComponent);
    (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({});
    const dashboard = await navigation;
    http.expectOne('/assets/i18n/en.json').flush({});
    http.expectOne('/api/dashboard').flush(emptyStats);
    dashboard.load();
    const old = http.expectOne('/api/dashboard');
    const auth = TestBed.inject(AuthService);
    auth.isAuthenticated.set(false);
    TestBed.tick();
    expect(old.cancelled).toBe(true);
    expect(dashboard.data()).toBeNull();
  });
});

describe('Unattended Dashboard session expiry', () => {
  it('clears an expired staff session and navigates to sign-in when the actual live connection closes without a 401', async () => {
    const realNow = Date.now;
    const exp = Math.floor(realNow() / 1000) + 30;
    localStorage.setItem('fastasys_auth_token', `header.${btoa(JSON.stringify({ exp }))}.signature`);
    localStorage.removeItem('fastasys_auth_user');
    sessionStorage.clear();

    const connection = {
      state: HubConnectionState.Disconnected,
      start: vi.fn(() => {
        connection.state = HubConnectionState.Connected;
        return Promise.resolve();
      }),
      stop: vi.fn(() => {
        connection.state = HubConnectionState.Disconnected;
        return Promise.resolve();
      }),
      invoke: vi.fn().mockResolvedValue(true),
      on: vi.fn(),
      onclose: vi.fn(),
    };
    vi.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue(connection as unknown as HubConnection);
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 204 }));
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
    const http = TestBed.inject(HttpTestingController);

    try {
      const harness = await RouterTestingHarness.create();
      const navigation = harness.navigateByUrl('/', DashboardComponent);
      (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({});
      const dashboard = await navigation;
      http.expectOne('/assets/i18n/en.json').flush({});
      http.expectOne('/api/dashboard').flush(emptyStats);
      (await vi.waitFor(() => http.expectOne('/api/dashboard/live-ticket'))).flush(null);
      (await vi.waitFor(() => http.expectOne('/api/dashboard'))).flush(emptyStats);
      const status = TestBed.inject(DashboardLiveStatus);
      expect(status.state()).toBe('live');
      dashboard.load();
      const oldRequest = http.expectOne('/api/dashboard');

      // Use the genuine AuthService token parser, not a mocked logout or a synthetic 401.
      vi.spyOn(Date, 'now').mockImplementation(() => realNow() + 60000);
      connection.state = HubConnectionState.Disconnected;
      const closed = connection.onclose.mock.calls[0][0] as () => void;
      closed();
      TestBed.tick();
      await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/login'));
      harness.detectChanges();

      expect(oldRequest.cancelled).toBe(true);
      expect(dashboard.data()).toBeNull();
      expect(status.state()).toBe('inactive');
      expect(TestBed.inject(AuthService).getToken()).toBeNull();
      expect(harness.routeNativeElement?.querySelector('#login-username')).not.toBeNull();
      expect(connection.stop).toHaveBeenCalled();
      http.expectNone('/api/dashboard/live-ticket');
      http.verify();
    } finally {
      vi.restoreAllMocks();
      localStorage.removeItem('fastasys_auth_token');
    }
  });
});
