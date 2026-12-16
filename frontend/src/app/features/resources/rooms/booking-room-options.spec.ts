import { describe, expect, it } from 'vitest';
import { bookingRoomOptions, shownRoom } from './booking-room-options';

describe('booking room choices', () => {
  const rooms = [
    { id: 5, name: 'Hal A', location: 'Hobro Idrætscenter' },
    { id: 2, name: 'B12', location: 'Mariagerfjord Gymnasium' },
    { id: 1, name: 'B2', location: 'Gymnasiet' },
  ];

  it('groups both location spellings and alphabetizes the rooms inside each site', () => {
    expect(bookingRoomOptions(rooms, key => key)).toEqual([
      { value: 1, label: 'B2', groupLabel: 'resources.roomSiteSchool' },
      { value: 2, label: 'B12', groupLabel: 'resources.roomSiteSchool' },
      { value: 5, label: 'Hal A', groupLabel: 'resources.roomSiteSportsCentre' },
    ]);
  });

  it('does not present an existing unavailable assignment as a dropdown option', () => {
    expect(shownRoom(rooms, 99)).toBeNull();
    expect(shownRoom(rooms, 5)).toBe(5);
  });
});
