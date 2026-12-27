import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HubConnection, HubConnectionBuilder, HttpTransportType } from '@microsoft/signalr';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from './auth.service';
import { CheckInLiveEvent, CheckInLiveService } from './check-in-live.service';
import type { PreviewSession } from './preview-storage';

describe('Check-in live session', () => {
  const authenticated = signal(true);
  const preview = signal<PreviewSession | null>(null);
  const user = signal({ id: 1 });
  let connection: {
    start: ReturnType<typeof vi.fn>;
    stop: ReturnType<typeof vi.fn>;
    invoke: ReturnType<typeof vi.fn>;
    on: ReturnType<typeof vi.fn>;
    onreconnecting: ReturnType<typeof vi.fn>;
    onreconnected: ReturnType<typeof vi.fn>;
    onclose: ReturnType<typeof vi.fn>;
  };

  beforeEach(() => {
    authenticated.set(true);
    preview.set(null);
    sessionStorage.clear();
    connection = {
      start: vi.fn().mockResolvedValue(undefined),
      stop: vi.fn().mockResolvedValue(undefined),
      invoke: vi.fn().mockResolvedValue(undefined),
      on: vi.fn(),
      onreconnecting: vi.fn(),
      onreconnected: vi.fn(),
      onclose: vi.fn(),
    };
    vi.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue(connection as unknown as HubConnection);
    TestBed.configureTestingModule({
      providers: [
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
  });

  afterEach(() => vi.restoreAllMocks());

  it('subscribes again after reconnect and stops on logout; uses one shared connection', async () => {
    const url = vi.spyOn(HubConnectionBuilder.prototype, 'withUrl');
    const service = TestBed.inject(CheckInLiveService);
    const events: CheckInLiveEvent[] = [];
    const subscription = service.events.subscribe(event => events.push(event));
    const second = service.events.subscribe();
    TestBed.tick();
    await vi.waitFor(() => expect(events).toContain('connected'));
    expect(connection.start).toHaveBeenCalledTimes(1);
    expect(connection.invoke).toHaveBeenCalledWith('Subscribe');
    expect(url).toHaveBeenCalledWith(
      '/api/live/check-ins',
      expect.objectContaining({ transport: HttpTransportType.LongPolling }),
    );
    const message = connection.on.mock.calls[0][1] as () => void;
    message();
    expect(events.at(-1)).toBe('changed');
    const reconnecting = connection.onreconnecting.mock.calls[0][0] as () => void;
    reconnecting();
    expect(events.at(-1)).toBe('unavailable');
    const reconnect = connection.onreconnected.mock.calls[0][0] as () => void;
    reconnect();
    await vi.waitFor(() => expect(connection.invoke).toHaveBeenCalledTimes(2));
    expect(events.at(-1)).toBe('connected');
    authenticated.set(false);
    TestBed.tick();
    await vi.waitFor(() => expect(connection.stop).toHaveBeenCalled());
    expect(events.at(-1)).toBe('unavailable');
    message();
    expect(events.at(-1)).toBe('unavailable');
    subscription.unsubscribe();
    second.unsubscribe();
  });

  it('does not open a connection with the actor token in a preview session', async () => {
    preview.set({
      ticket: 'synthetic',
      actorId: 1,
      expiresAt: '',
      user: { id: 2, username: '', email: '', firstName: '', lastName: '', roles: [], privileges: [] },
    });
    const service = TestBed.inject(CheckInLiveService);
    const events: CheckInLiveEvent[] = [];
    const subscription = service.events.subscribe(event => events.push(event));
    TestBed.tick();
    await vi.waitFor(() => expect(events).toContain('unavailable'));
    expect(connection.start).not.toHaveBeenCalled();
    subscription.unsubscribe();
  });
});
