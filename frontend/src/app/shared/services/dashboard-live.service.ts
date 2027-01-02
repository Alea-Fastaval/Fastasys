import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { HubConnectionBuilder, HubConnectionState, HttpTransportType, LogLevel } from '@microsoft/signalr';
import { Observable, distinctUntilChanged, firstValueFrom, of, share, switchMap, timeout } from 'rxjs';
import { AuthService } from './auth.service';
import { readAccessPreview } from './preview-storage';

export type DashboardLiveEvent = 'connected' | 'unavailable' | 'changed';
export type DashboardLiveState = 'inactive' | 'live' | 'reconnecting' | 'stale' | 'preview';

// View-owned status shared with navigation, without the sidebar subscribing to the transport.
@Injectable({ providedIn: 'root' })
export class DashboardLiveStatus {
  private readonly auth = inject(AuthService);
  readonly active = signal(false);
  readonly connected = signal(false);
  readonly hasConnected = signal(false);
  readonly snapshotReady = signal(false);
  readonly snapshotEpoch = signal(0);
  readonly stale = signal(false);
  readonly state = computed<DashboardLiveState>(() => {
    if (!this.active()) return 'inactive';
    if (this.stale()) return 'stale';
    if (this.auth.accessPreview() || readAccessPreview()) return 'preview';
    return this.connected() && this.snapshotReady() ? 'live' : 'reconnecting';
  });

  public activate(): void {
    this.resetSnapshot();
    this.active.set(true);
  }

  public resetSnapshot(): void {
    this.snapshotEpoch.update(epoch => epoch + 1);
    this.connected.set(false);
    this.hasConnected.set(false);
    this.snapshotReady.set(false);
    this.stale.set(false);
  }

  public deactivate(): void {
    this.active.set(false);
    this.resetSnapshot();
  }

  public connectionChanged(connected: boolean): void {
    if (connected && !this.connected()) {
      this.snapshotEpoch.update(epoch => epoch + 1);
      this.snapshotReady.set(false);
    } else if (!connected) {
      this.snapshotReady.set(false);
    }
    this.connected.set(connected);
    if (connected) this.hasConnected.set(true);
  }

  public snapshotReceived(epoch: number): void {
    if (this.connected() && epoch === this.snapshotEpoch()) this.snapshotReady.set(true);
  }
}

// One dashboard connection while the signed-in view is open. No bearer goes in a WebSocket URL.
@Injectable({ providedIn: 'root' })
export class DashboardLiveService {
  private readonly auth = inject(AuthService);
  private readonly http = inject(HttpClient);
  private readonly token = computed(() => {
    if (!this.auth.isAuthenticated() || this.auth.accessPreview() || readAccessPreview()) return null;
    this.auth.currentUser();
    return this.auth.getToken();
  });

  public readonly events: Observable<DashboardLiveEvent> = toObservable(this.token).pipe(
    distinctUntilChanged(),
    switchMap(token => (token ? this.connect(token) : of<DashboardLiveEvent>('unavailable'))),
    share(),
  );

  private connect(token: string): Observable<DashboardLiveEvent> {
    return new Observable(subscriber => {
      const key = crypto.randomUUID().replaceAll('-', '');
      let stopped = false;
      let starting = false;
      let subscribing = false;
      let ready = false;
      let retry: ReturnType<typeof setTimeout> | undefined;
      const sameSession = () =>
        !stopped &&
        this.auth.isAuthenticated() &&
        this.auth.hasUnexpiredToken() &&
        !this.auth.accessPreview() &&
        !readAccessPreview() &&
        this.auth.getToken() === token;
      const release = () => {
        void fetch(`/api/live/dashboard/release?key=${key}`, { method: 'POST', credentials: 'same-origin' }).catch(
          () => undefined,
        );
      };
      const connection = new HubConnectionBuilder()
        .withUrl(`/api/live/dashboard?key=${key}`, {
          transport: HttpTransportType.WebSockets | HttpTransportType.LongPolling,
          withCredentials: true,
        })
        .configureLogging(LogLevel.None)
        .build();

      // Every connection/reconnect mints a fresh dashboard-scoped cookie using ordinary bearer HTTP.
      // The old correlation ID belongs to this tab only and is never a credential by itself.
      const scheduleRetry = () => {
        if (!sameSession() || retry !== undefined) return;
        retry = setTimeout(
          () => {
            retry = undefined;
            void start();
          },
          5000 + Math.random() * 2000,
        );
      };
      const subscribe = async () => {
        if (!sameSession() || subscribing) return;
        subscribing = true;
        try {
          ready = await connection.invoke<boolean>('Subscribe');
          if (sameSession()) subscriber.next(ready ? 'connected' : 'unavailable');
        } finally {
          subscribing = false;
        }
      };
      const start = async () => {
        if (!sameSession() || starting || connection.state !== HubConnectionState.Disconnected) return;
        starting = true;
        try {
          await firstValueFrom(this.http.post('/api/dashboard/live-ticket', { key }).pipe(timeout(15000)));
          if (!sameSession()) {
            release();
            return;
          }
          await connection.start();
          if (!sameSession()) {
            await connection.stop();
            return;
          }
          await subscribe();
        } catch {
          if (!sameSession()) return;
          subscriber.next('unavailable');
          await connection.stop();
          scheduleRetry();
        } finally {
          starting = false;
        }
      };
      const resubscribe = async () => {
        if (!sameSession() || connection.state !== HubConnectionState.Connected) return;
        try {
          await subscribe();
        } catch {
          if (!sameSession()) return;
          subscriber.next('unavailable');
          await connection.stop();
          scheduleRetry();
        }
      };
      connection.on('DashboardChanged', () => {
        if (!sameSession()) return;
        if (!ready) void resubscribe();
        subscriber.next('changed');
      });
      connection.on('DashboardUnavailable', () => {
        ready = false;
        if (sameSession()) subscriber.next('unavailable');
      });
      connection.on('DashboardResubscribe', () => void resubscribe());
      connection.onclose(() => {
        ready = false;
        if (!sameSession()) return;
        subscriber.next('unavailable');
        scheduleRetry();
      });
      const focus = () => void resubscribe();
      window.addEventListener('focus', focus);
      // Detect a failed database listener or changed convention even if no hint can arrive.
      const health = setInterval(focus, 60000);
      subscriber.next('unavailable');
      void start();
      return () => {
        stopped = true;
        window.removeEventListener('focus', focus);
        clearTimeout(retry);
        clearInterval(health);
        void connection.stop();
        // Logout/route teardown removes this tab's cookie without sending the staff bearer. A failed
        // release has no ordinary API access and the protected cookie still expires automatically.
        release();
      };
    });
  }
}
