import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, input, OnInit, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Button, Table, Tabs } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { CONVENTION_TIME_ZONE } from '../../../shared/utils/convention-time';
import { RoomFiles } from './room-files';

interface RoomActivity {
  readonly id: number;
  readonly activityId: number;
  readonly activityName: string;
  readonly start: string;
  readonly end: string;
  readonly teamNumber?: number | null;
}

@Component({
  selector: 'app-room-details',
  imports: [Button, RoomFiles, Table, Tabs, TranslatePipe],
  templateUrl: './room-details.html',
  styleUrl: './room-details.scss',
})
export class RoomDetails implements OnInit {
  readonly roomId = input.required<number>();
  readonly name = input.required<string>();
  readonly location = input.required<string>();
  readonly description = input.required<string>();
  readonly capacity = input.required<number>();
  readonly sleepingCapacity = input<number | null>(null);
  readonly bookable = input(true);
  readonly mayEdit = input(false);
  readonly attributes = input<readonly { id: number; name: string; value: string }[]>([]);
  readonly edit = output();
  readonly photoCountChange = output<number>();
  readonly overlayBusy = output<boolean>();

  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly i18n = inject(TranslationService);
  protected readonly fileInteractionLocked = signal(false);

  protected onFileInteractionLock(locked: boolean): void {
    this.fileInteractionLocked.set(locked);
    this.overlayBusy.emit(locked);
  }

  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly activities = signal<RoomActivity[]>([]);
  private readonly dayFormatter = computed(
    () =>
      new Intl.DateTimeFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        timeZone: CONVENTION_TIME_ZONE,
        weekday: 'short',
        day: 'numeric',
        month: 'short',
      }),
  );
  private readonly weekdayFormatter = computed(
    () =>
      new Intl.DateTimeFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        timeZone: CONVENTION_TIME_ZONE,
        weekday: 'short',
      }),
  );
  private readonly timeFormatter = computed(
    () =>
      new Intl.DateTimeFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
        timeZone: CONVENTION_TIME_ZONE,
        hour: '2-digit',
        minute: '2-digit',
        hourCycle: 'h23',
      }),
  );

  ngOnInit(): void {
    this.loadActivities();
  }

  protected loadActivities(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.http
      .get<RoomActivity[]>(`/api/rooms/${this.roomId()}/activities`)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: activities => {
          this.activities.set(activities);
          this.loading.set(false);
        },
        error: () => {
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  protected activityTime(activity: RoomActivity): string {
    return this.formatActivityTime(activity, this.weekdayFormatter());
  }

  protected activityDateRange(activity: RoomActivity): string {
    return this.formatActivityTime(activity, this.dayFormatter());
  }

  private formatActivityTime(activity: RoomActivity, day: Intl.DateTimeFormat): string {
    const start = new Date(activity.start);
    const end = new Date(activity.end);
    const time = this.timeFormatter();
    const startLabel = `${day.format(start)} ${time.format(start)}`;
    const nextDay = this.dayFormatter().format(start) !== this.dayFormatter().format(end);
    return nextDay ? `${startLabel}–${day.format(end)} ${time.format(end)}` : `${startLabel}–${time.format(end)}`;
  }
}
