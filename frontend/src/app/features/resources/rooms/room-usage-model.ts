import type { ActivityType } from '@shared/types/activities.types';
import type { RunSeatRole } from '@shared/types/runs.types';
import { CONVENTION_TIME_ZONE, toConventionTime } from '@shared/utils/convention-time';

export interface RoomUsageBooking {
  readonly roomId: number;
  readonly start: string;
  readonly end: string;
  readonly isExclusive: boolean;
  readonly activityId: number | null;
  readonly activityName: string | null;
  readonly teamNumber: number | null;
  readonly activityType: ActivityType | null;
  readonly bookingId: number | null;
}

export interface RoomUsageDetails {
  readonly selectedTeamNumber: number;
  readonly teams: readonly {
    readonly number: number;
    readonly roomName: string | null;
    readonly members: readonly { readonly name: string; readonly role: RunSeatRole }[];
  }[];
}

export interface RoomUsageSnapshot {
  readonly firstDay: string | null;
  readonly lastDay: string | null;
  readonly day: string | null;
  readonly start: string | null;
  readonly end: string | null;
  readonly bookings: readonly RoomUsageBooking[];
}

export interface RoomUsageInterval {
  readonly start: number;
  readonly end: number;
}

export interface PositionedRoomBooking {
  readonly booking: RoomUsageBooking;
  readonly offsetPercent: number;
  readonly widthPercent: number;
  readonly lane: number;
}

const minute = 60_000;
const copenhagenClock = new Intl.DateTimeFormat('en-GB', {
  timeZone: CONVENTION_TIME_ZONE,
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
});

export function roomUsageInterval(start: string | null, end: string | null): RoomUsageInterval | null {
  const beginning = start ? Date.parse(start) : Number.NaN;
  const ending = end ? Date.parse(end) : Number.NaN;
  return ending > beginning ? { start: beginning, end: ending } : null;
}

export function usageClockTime(instant: string | number): string {
  return copenhagenClock.format(typeof instant === 'string' ? Date.parse(instant) : instant);
}

export function formatUsageTime(instant: string, festivalDay: string): string {
  const local = toConventionTime(instant);
  const localDate = Date.UTC(local.year, local.month - 1, local.day);
  const relativeDay = (localDate - Date.parse(festivalDay + 'T00:00:00Z')) / 86_400_000;
  const time = usageClockTime(instant);
  return relativeDay === 0 ? time : time + (relativeDay > 0 ? ' (+' : ' (−') + Math.abs(relativeDay) + ')';
}

export function formatBookingTimes(booking: RoomUsageBooking, locale: string) {
  // Format the actual dates of both ends, rather than deriving them from the displayed festival day.
  const dayFormat = new Intl.DateTimeFormat(locale, {
    weekday: 'short',
    day: 'numeric',
    month: 'long',
    timeZone: CONVENTION_TIME_ZONE,
  });
  const timeFormat = new Intl.DateTimeFormat(locale, {
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
    timeZone: CONVENTION_TIME_ZONE,
  });
  const start = new Date(booking.start);
  const end = new Date(booking.end);
  const first = toConventionTime(start);
  const last = toConventionTime(end);
  const sameDate = first.year === last.year && first.month === last.month && first.day === last.day;
  return {
    startLabel: dayFormat.format(start) + ' ' + timeFormat.format(start),
    endLabel: (sameDate ? '' : dayFormat.format(end) + ' ') + timeFormat.format(end),
  };
}

export function shiftUsageDay(isoDay: string, days: number): string {
  // A calendar-date operation, not an instant in the browser's local time zone.
  const day = new Date(isoDay + 'T00:00:00Z');
  day.setUTCDate(day.getUTCDate() + days);
  return day.toISOString().slice(0, 10);
}

export function usageTicks(interval: RoomUsageInterval, stepMinutes: number): readonly number[] {
  if (!Number.isFinite(stepMinutes) || stepMinutes <= 0) return [];
  const step = stepMinutes * minute;
  const ticks: number[] = [];
  for (let at = interval.start; at < interval.end; at += step) ticks.push(at);
  return ticks;
}

export function roomHasBooking(bookings: readonly RoomUsageBooking[], interval: RoomUsageInterval): boolean {
  return bookings.some(booking => {
    const span = roomUsageInterval(booking.start, booking.end);
    return span !== null && span.start < interval.end && span.end > interval.start;
  });
}

export function bookingUsageWindow(
  bookings: readonly RoomUsageBooking[],
  festivalDay: RoomUsageInterval,
): RoomUsageInterval | null {
  let first = festivalDay.end;
  let last = festivalDay.start;
  for (const booking of bookings) {
    const interval = roomUsageInterval(booking.start, booking.end);
    if (!interval) continue;
    const start = Math.max(interval.start, festivalDay.start);
    const end = Math.min(interval.end, festivalDay.end);
    if (end <= start) continue;
    first = Math.min(first, start);
    last = Math.max(last, end);
  }
  return last > first ? { start: first, end: last } : null;
}

export function positionBookings(
  bookings: readonly RoomUsageBooking[],
  window: RoomUsageInterval,
): readonly PositionedRoomBooking[] {
  const clipped = bookings.flatMap(booking => {
    const time = roomUsageInterval(booking.start, booking.end);
    if (!time) return [];
    const start = Math.max(time.start, window.start);
    const end = Math.min(time.end, window.end);
    return end > start ? [{ booking, start, end }] : [];
  });
  const ends: number[] = [];
  const elapsed = window.end - window.start;
  return clipped
    .sort((a, b) => a.start - b.start || b.end - a.end)
    .map(({ booking, start, end }) => {
      const idleLane = ends.findIndex(occupiedUntil => occupiedUntil <= start);
      const lane = idleLane < 0 ? ends.length : idleLane;
      ends[lane] = end;
      return {
        booking,
        offsetPercent: (100 * (start - window.start)) / elapsed,
        widthPercent: (100 * (end - start)) / elapsed,
        lane,
      };
    });
}
