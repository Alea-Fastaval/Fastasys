import { signal } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { HubConnection, HubConnectionBuilder, HubConnectionState, HttpTransportType } from '@microsoft/signalr';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from './auth.service';
import { DashboardLiveEvent, DashboardLiveService } from './dashboard-live.service';
import type { PreviewSession } from './preview-storage';

describe('Dashboard live connection', () => {
  const authenticated = signal(true);
  const preview = signal<PreviewSession | null>(null);
  const user = signal({ id: 1 });
  let http: HttpTestingController;
  let connection: {
    state: HubConnectionState;
    start: ReturnType<typeof vi.fn>;
    stop: ReturnType<typeof vi.fn>;
    invoke: ReturnType<typeof vi.fn>;
    on: ReturnType<typeof vi.fn>;
    onclose: ReturnType<typeof vi.fn>;
  };

  beforeEach(() => {
    authenticated.set(true);
    preview.set(null);
    sessionStorage.clear();
    connection = {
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
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 204 }));
    vi.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue(connection as unknown as HubConnection);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: authenticated,
            accessPreview: preview,
            currentUser: user,
            getToken: () => 'synthetic-token',
            hasUnexpiredToken: () => true,
          },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('mints a cookie before WebSocket negotiation and shares one connection; logout stops it', async () => {
    const url = vi.spyOn(HubConnectionBuilder.prototype, 'withUrl');
    const service = TestBed.inject(DashboardLiveService);
    const events: DashboardLiveEvent[] = [];
    const subscription = service.events.subscribe(event => events.push(event));
    const second = service.events.subscribe();
    TestBed.tick();
    const ticket = http.expectOne('/api/dashboard/live-ticket');
    const key = ticket.request.body.key;
    expect(connection.start).not.toHaveBeenCalled();
    ticket.flush(null);
    await vi.waitFor(() => expect(events).toContain('connected'));
    expect(connection.start).toHaveBeenCalledTimes(1);
    expect(connection.invoke).toHaveBeenCalledWith('Subscribe');
    expect(url).toHaveBeenCalledWith(`/api/live/dashboard?key=${key}`, {
      transport: HttpTransportType.WebSockets | HttpTransportType.LongPolling,
      withCredentials: true,
    });
    const changed = connection.on.mock.calls.find(call => call[0] === 'DashboardChanged')?.[1] as () => void;
    changed();
    expect(events.at(-1)).toBe('changed');
    authenticated.set(false);
    TestBed.tick();
    await vi.waitFor(() => expect(connection.stop).toHaveBeenCalled());
    expect(events.at(-1)).toBe('unavailable');
    expect(fetch).toHaveBeenCalledWith(`/api/live/dashboard/release?key=${key}`, {
      method: 'POST',
      credentials: 'same-origin',
    });
    changed();
    expect(events.at(-1)).toBe('unavailable');
    subscription.unsubscribe();
    second.unsubscribe();
  });

  it('does not mint a cookie or connect as the original actor during access preview', async () => {
    preview.set({
      ticket: 'synthetic',
      actorId: 1,
      expiresAt: '',
      user: { id: 2, username: '', email: '', firstName: '', lastName: '', roles: [], privileges: [] },
    });
    const events: DashboardLiveEvent[] = [];
    const subscription = TestBed.inject(DashboardLiveService).events.subscribe(event => events.push(event));
    TestBed.tick();
    await vi.waitFor(() => expect(events).toContain('unavailable'));
    http.expectNone('/api/dashboard/live-ticket');
    expect(connection.start).not.toHaveBeenCalled();
    subscription.unsubscribe();
  });
});
