import { Injectable, computed, inject } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { HubConnectionBuilder, HubConnectionState, HttpTransportType, LogLevel } from '@microsoft/signalr';
import { Observable, distinctUntilChanged, of, share, switchMap } from 'rxjs';
import { AuthService } from './auth.service';
import { readAccessPreview } from './preview-storage';

export type CheckInLiveEvent = 'connected' | 'unavailable' | 'changed';

// One connection shared by consumers while the signed-in dashboard is open. Preview sessions use HTTP only.
@Injectable({ providedIn: 'root' })
export class CheckInLiveService {
  private readonly auth = inject(AuthService);
  private readonly token = computed(() => {
    if (!this.auth.isAuthenticated() || this.auth.accessPreview() || readAccessPreview()) return null;
    this.auth.currentUser(); // Re-evaluate when the signed-in identity changes.
    return this.auth.getToken();
  });

  public readonly events: Observable<CheckInLiveEvent> = toObservable(this.token).pipe(
    distinctUntilChanged(),
    switchMap(token => (token ? this.connect(token) : of<CheckInLiveEvent>('unavailable'))),
    share(),
  );

  private connect(token: string): Observable<CheckInLiveEvent> {
    return new Observable(subscriber => {
      let stopped = false;
      let retry: ReturnType<typeof setTimeout> | undefined;
      const sameSession = () =>
        !stopped &&
        this.auth.isAuthenticated() &&
        this.auth.hasUnexpiredToken() &&
        !this.auth.accessPreview() &&
        !readAccessPreview() &&
        this.auth.getToken() === token;
      const connection = new HubConnectionBuilder()
        .withUrl('/api/live/check-ins', {
          // Header-authenticated transport until all reverse proxies can safely support bearer URLs.
          transport: HttpTransportType.LongPolling,
          accessTokenFactory: () => (sameSession() ? token : ''),
        })
        .withAutomaticReconnect()
        .configureLogging(LogLevel.None)
        .build();

      const scheduleRetry = () => {
        if (!sameSession() || retry !== undefined) return;
        retry = setTimeout(() => {
          retry = undefined;
          void start();
        }, 5000);
      };
      const subscribe = async () => {
        await connection.invoke('Subscribe');
        if (sameSession()) subscriber.next('connected');
      };
      const start = async () => {
        if (!sameSession()) return;
        try {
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
        }
      };
      connection.on('CheckInsChanged', () => {
        if (sameSession()) subscriber.next('changed');
      });
      connection.onreconnecting(() => subscriber.next('unavailable'));
      const resubscribe = async () => {
        if (!sameSession()) return;
        try {
          await subscribe();
        } catch {
          subscriber.next('unavailable');
          await connection.stop();
          scheduleRetry();
        }
      };
      connection.onreconnected(() => {
        void resubscribe();
      });
      const focus = () => {
        if (connection.state === HubConnectionState.Connected) void resubscribe();
      };
      window.addEventListener('focus', focus);
      connection.onclose(() => {
        if (!sameSession()) return;
        subscriber.next('unavailable');
        scheduleRetry();
      });
      subscriber.next('unavailable');
      void start();
      return () => {
        stopped = true;
        window.removeEventListener('focus', focus);
        clearTimeout(retry);
        void connection.stop();
      };
    });
  }
}
