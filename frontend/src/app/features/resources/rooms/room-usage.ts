import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Button, Checkbox, Icon, Input, Select, Tooltip } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import type { Room } from '@shared/types';
import { ACTIVITY_VIEW } from '@shared/types/module-privileges';
import { datesBetween } from '@shared/utils/convention-time';
import { mapForRoom, roomMaps } from './room-maps';
import {
  type RoomUsageBooking,
  type RoomUsageSnapshot,
  formatUsageTime,
  positionBookings,
  roomHasBooking,
  roomUsageInterval,
  shiftUsageDay,
  usageClockTime,
  usageTicks,
} from './room-usage-model';

type UsageRoom = Room & { readonly isBookable?: boolean };

@Component({
  selector: 'app-room-usage',
  imports: [Button, Checkbox, FormsModule, Icon, Input, RouterLink, Select, Tooltip, TranslatePipe],
  templateUrl: './room-usage.html',
  styleUrl: './room-usage.scss',
})
export class RoomUsage {
  readonly rooms = input.required<readonly UsageRoom[]>();
  readonly roomsLoading = input(false);
  readonly roomsFailed = input(false);
  private readonly i18n = inject(TranslationService);
  private readonly auth = inject(AuthService);
  protected readonly mayViewActivity = computed(() => this.auth.hasPrivilege(...ACTIVITY_VIEW));
  private readonly day = signal<string | null>(null);
  protected readonly query = signal('');
  protected readonly venue = signal<string | null>(null);
  protected readonly from = signal<number | null>(null);
  protected readonly to = signal<number | null>(null);
  protected readonly freeOnly = signal(false);
  protected readonly activeBooking = signal<{ booking: RoomUsageBooking; room: string } | null>(null);
  protected readonly data = httpResource<RoomUsageSnapshot>(() => {
    const day = this.day();
    return { url: '/api/rooms/usage', params: day ? { day } : undefined };
  });
  // Do not display stale occupancy as the new day's data while loading or on failure.
  protected readonly snapshot = computed(() => (this.data.hasValue() ? this.data.value() : null));
  protected readonly window = computed(() =>
    roomUsageInterval(this.snapshot()?.start ?? null, this.snapshot()?.end ?? null),
  );
  // Keep the day picker mounted while the selected day is loading so keyboard focus is not lost.
  protected readonly dayRange = linkedSignal<RoomUsageSnapshot | null, RoomUsageSnapshot | null>({
    source: this.snapshot,
    computation: (next, previous) => next ?? previous?.value ?? null,
  });
  protected readonly selectedDay = computed(() => this.day() ?? this.dayRange()?.day ?? null);
  protected readonly days = computed(() => {
    const snapshot = this.dayRange();
    if (!snapshot?.firstDay || !snapshot.lastDay) return [];
    const formatter = new Intl.DateTimeFormat(this.i18n.currentLang(), {
      weekday: 'short',
      day: 'numeric',
      month: 'short',
      timeZone: 'UTC',
    });
    return datesBetween(snapshot.firstDay, snapshot.lastDay).map(value => ({
      value,
      label: formatter.format(new Date(value + 'T00:00:00Z')),
    }));
  });
  protected readonly venueOptions = computed(() => [
    { value: null, label: this.i18n.translate('resources.roomMapAllSites') },
    ...roomMaps.map(map => ({ value: map.id, label: this.i18n.translate(map.siteLabelKey) })),
  ]);
  protected readonly ticks = computed(() => {
    const window = this.window();
    if (!window) return [];
    return usageTicks(window, 30).map(at => ({
      at,
      offset: (100 * (at - window.start)) / (window.end - window.start),
      label: usageClockTime(at),
      midnight: at === this.midnight(),
    }));
  });
  protected readonly clockOptions = computed(() => {
    const window = this.window();
    if (!window) return [];
    const midnight = this.midnight();
    const seen = new Map<string, number>();
    const options = [...usageTicks(window, 15), window.end].map(value => {
      const clock = usageClockTime(value);
      const isNextDay = midnight !== null && value >= midnight;
      const label = isNextDay ? clock + ' (+1)' : clock;
      const offsetOccurrence = (seen.get(label) ?? 0) + 1;
      seen.set(label, offsetOccurrence);
      return { value, label, offsetOccurrence };
    });
    return options.map(({ value, label, offsetOccurrence }) => ({
      value,
      label: (seen.get(label) ?? 0) > 1 ? label + ' · ' + offsetOccurrence : label,
    }));
  });
  protected readonly fromOptions = computed(() => [
    { value: null, label: this.i18n.translate('resources.roomUsageStart') },
    ...this.clockOptions().slice(0, -1),
  ]);
  protected readonly toOptions = computed(() => [
    { value: null, label: this.i18n.translate('resources.roomUsageEnd') },
    ...this.clockOptions().slice(1),
  ]);
  protected readonly interval = computed(() => {
    const start = this.from();
    const end = this.to();
    return start !== null && end !== null && end > start ? { start, end } : null;
  });
  protected readonly invalidInterval = computed(() => {
    const from = this.from();
    const to = this.to();
    return from !== null && to !== null && to <= from;
  });
  private readonly midnight = computed(() => {
    const window = this.window();
    if (!window) return null;
    return usageTicks(window, 30).find(at => usageClockTime(at) === '00:00') ?? null;
  });
  private readonly groupedBookings = computed(() => {
    const map = new Map<number, RoomUsageBooking[]>();
    for (const booking of this.snapshot()?.bookings ?? []) {
      const row = map.get(booking.roomId) ?? [];
      row.push(booking);
      map.set(booking.roomId, row);
    }
    return map;
  });
  private readonly matchingRooms = computed(() => {
    const query = this.query().trim().toLocaleLowerCase(this.i18n.currentLang());
    return this.rooms()
      .map(room => ({
        room,
        venue: mapForRoom(room),
        bookings: this.groupedBookings().get(room.id) ?? [],
        bookable: room.isBookable !== false,
      }))
      .filter(({ room, venue }) => {
        if (this.venue() !== null && venue?.id !== this.venue()) return false;
        const searchable = venue ? this.i18n.translate(venue.siteLabelKey) : room.location;
        return [room.name, room.location, searchable].some(value =>
          value.toLocaleLowerCase(this.i18n.currentLang()).includes(query),
        );
      })
      .sort((a, b) => a.room.name.localeCompare(b.room.name, this.i18n.currentLang(), { numeric: true }));
  });
  protected readonly freeRooms = computed(() => {
    const interval = this.interval();
    if (!interval) return [];
    return this.matchingRooms().filter(({ bookings, bookable }) => bookable && !roomHasBooking(bookings, interval));
  });
  protected readonly groups = computed(() => {
    const window = this.window();
    if (!window) return [];
    const rows = (this.freeOnly() && this.interval() ? this.freeRooms() : this.matchingRooms()).map(row => {
      const positioned = positionBookings(row.bookings, window);
      return { ...row, positioned, lanes: positioned.reduce((lanes, item) => Math.max(lanes, item.lane + 1), 1) };
    });
    const groups = [
      ...roomMaps.map(map => ({ id: map.id, label: this.i18n.translate(map.siteLabelKey) })),
      { id: null, label: this.i18n.translate('resources.roomUsageOtherVenues') },
    ];
    return groups
      .map(group => ({ ...group, rows: rows.filter(row => (row.venue?.id ?? null) === group.id) }))
      .filter(group => group.rows.length > 0);
  });
  protected readonly agenda = computed(() =>
    this.groups()
      .flatMap(group =>
        group.rows.flatMap(row =>
          row.positioned.map(({ booking }) => ({ booking, room: row.room, venue: group.label })),
        ),
      )
      .sort((a, b) => Date.parse(a.booking.start) - Date.parse(b.booking.start)),
  );

  protected pickDay(day: string | null): void {
    if (!day || day === this.selectedDay()) return;
    this.activeBooking.set(null);
    this.from.set(null);
    this.to.set(null);
    this.freeOnly.set(false);
    this.day.set(day);
  }

  protected stepDay(delta: number): void {
    const snapshot = this.dayRange();
    const selected = this.selectedDay();
    if (!selected || !snapshot?.firstDay || !snapshot.lastDay) return;
    const day = shiftUsageDay(selected, delta);
    if (day >= snapshot.firstDay && day <= snapshot.lastDay) this.pickDay(day);
  }

  protected setTime(endpoint: 'from' | 'to', value: number | null): void {
    this[endpoint].set(value);
    this.activeBooking.set(null);
    if (!this.interval()) this.freeOnly.set(false);
  }

  protected timeRange(booking: RoomUsageBooking): string {
    const day = this.snapshot()?.day;
    if (!day) return '';
    return formatUsageTime(booking.start, day) + '–' + formatUsageTime(booking.end, day);
  }

  protected bookingLabel(booking: RoomUsageBooking): string {
    return booking.activityName?.trim() || this.i18n.translate('resources.roomUsageOccupied');
  }
}
