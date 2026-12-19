import { describe, expect, it } from 'vitest';
import {
  type RoomUsageBooking,
  bookingUsageWindow,
  formatBookingTimes,
  formatUsageTime,
  positionBookings,
  roomHasBooking,
  roomUsageInterval,
  shiftUsageDay,
  usageClockTime,
  usageTicks,
} from './room-usage-model';

function booking(start: string, end: string): RoomUsageBooking {
  return {
    roomId: 1,
    start,
    end,
    isExclusive: false,
    activityId: null,
    activityName: null,
    teamNumber: null,
    activityType: null,
    bookingId: null,
  };
}

describe('room usage day geometry', () => {
  it('uses 46 half-hours on the 23-hour Danish spring-clock festival day', () => {
    const interval = roomUsageInterval('2027-03-27T03:00:00Z', '2027-03-28T02:00:00Z');
    if (!interval) throw new Error('Missing fixture interval');
    const ticks = usageTicks(interval, 30);
    expect(ticks).toHaveLength(46);
    expect(ticks.slice(-5).map(usageClockTime)).toEqual(['00:30', '01:00', '01:30', '03:00', '03:30']);
    expect(usageClockTime(ticks[0])).toBe('04:00');
    expect(shiftUsageDay('2027-03-27', 1)).toBe('2027-03-28');
  });

  it('labels midnight carryover and multiple-day spans using the Copenhagen date', () => {
    expect(formatUsageTime('2027-03-26T23:59:00Z', '2027-03-27')).toBe('00:59');
    expect(formatUsageTime('2027-03-26T22:59:00Z', '2027-03-27')).toBe('23:59 (−1)');
    expect(formatUsageTime('2027-03-28T22:15:00Z', '2027-03-27')).toBe('00:15 (+2)');
  });

  it('repeats the local calendar date only when the booking ends on a different day', () => {
    expect(formatBookingTimes(booking('2027-03-24T09:00:00Z', '2027-03-24T12:15:00Z'), 'da-DK')).toEqual({
      startLabel: 'ons. 24. marts 10.00',
      endLabel: '13.15',
    });
    expect(formatBookingTimes(booking('2027-03-24T21:45:00Z', '2027-03-25T00:15:00Z'), 'da-DK')).toEqual({
      startLabel: 'ons. 24. marts 22.45',
      endLabel: 'tors. 25. marts 01.15',
    });
  });

  it('does not round or count reservations that only touch the chosen interval', () => {
    const interval = roomUsageInterval('2027-03-25T12:15:00Z', '2027-03-25T12:45:00Z');
    if (!interval) throw new Error('Missing fixture interval');
    expect(
      roomHasBooking(
        [
          booking('2027-03-25T12:00:00Z', '2027-03-25T12:15:00Z'),
          booking('2027-03-25T12:45:00Z', '2027-03-25T13:00:00Z'),
        ],
        interval,
      ),
    ).toBe(false);
    expect(roomHasBooking([booking('2027-03-25T12:14:00Z', '2027-03-25T12:16:00Z')], interval)).toBe(true);
  });

  it('trims to exact booking edges, clipping only at the festival-day boundary', () => {
    const day = roomUsageInterval('2027-03-26T03:00:00Z', '2027-03-27T03:00:00Z');
    if (!day) throw new Error('Missing fixture interval');
    const before = booking('2027-03-26T02:25:00Z', '2027-03-26T02:55:00Z');
    const afternoon = booking('2027-03-26T12:15:00Z', '2027-03-26T13:29:00Z');
    const night = booking('2027-03-27T01:29:00Z', '2027-03-27T02:43:00Z');
    expect(bookingUsageWindow([before], day)).toBeNull();
    expect(bookingUsageWindow([afternoon, night], day)).toEqual(roomUsageInterval(afternoon.start, night.end));
    const overnight = booking('2027-03-27T02:43:00Z', '2027-03-27T04:15:00Z');
    expect(bookingUsageWindow([afternoon, overnight], day)).toEqual({
      start: Date.parse(afternoon.start),
      end: day.end,
    });
  });

  it('clips display at the window, retains exact proportions, and separates overlapping bookings', () => {
    const window = roomUsageInterval('2027-03-25T12:00:00Z', '2027-03-25T14:00:00Z');
    if (!window) throw new Error('Missing fixture interval');
    const outside = booking('2027-03-25T11:00:00Z', '2027-03-25T12:00:00Z');
    const clipped = booking('2027-03-25T11:50:00Z', '2027-03-25T12:30:00Z');
    const overlap = booking('2027-03-25T12:15:00Z', '2027-03-25T13:10:00Z');
    const next = booking('2027-03-25T12:30:00Z', '2027-03-25T14:10:00Z');
    expect(positionBookings([outside, next, clipped, overlap], window)).toEqual([
      { booking: clipped, offsetPercent: 0, widthPercent: 25, lane: 0 },
      { booking: overlap, offsetPercent: 12.5, widthPercent: (100 * 55) / 120, lane: 1 },
      { booking: next, offsetPercent: 25, widthPercent: 75, lane: 0 },
    ]);
  });
});
