import { describe, expect, it } from 'vitest';
import type { Room } from '@shared/types';
import { mapForRoom, markerForRoom, roomForMarker, roomMaps } from './room-maps';

const room = (id: number, name: string, location: string): Room => ({
  id,
  name,
  location,
  capacity: 0,
  description: '',
});

describe('historic room map associations', () => {
  it('only links a recognized room name to a confirmed venue', () => {
    const gym = roomMaps[0];
    const hobro = roomMaps[1];
    const b34 = room(1, 'Lokale B.34', 'Mariagerfjord Gymnasium · Stuen');
    expect(mapForRoom(b34)).toBe(gym);
    expect(markerForRoom(gym, b34)?.label).toBe('B34');
    expect(markerForRoom(hobro, b34)).toBeUndefined();
    expect(markerForRoom(gym, room(2, 'B34', 'Ukendt'))).toBeUndefined();
    expect(mapForRoom(room(3, 'B34', 'Gymnasium Ny'))).toBeUndefined();
  });

  it('does not silently link a drawing to an ambiguous room', () => {
    const gym = roomMaps[0];
    const b34 = gym.pins.find(pin => pin.label === 'B34');
    if (!b34) throw new Error('B34 should be present on the Gymnasium drawing');
    const original = room(1, 'B34', 'Gymnasiet');
    expect(roomForMarker(gym, b34, [original])).toBe(original);
    expect(roomForMarker(gym, b34, [original, room(2, 'B 34', 'Gymnasiet')])).toBeUndefined();
  });

  it('stores pin coordinates relative to the original drawing', () => {
    expect(new Set(roomMaps.map(map => map.id)).size).toBe(roomMaps.length);
    for (const map of roomMaps) {
      expect(map.pins.every(pin => pin.x >= 0 && pin.x <= 1 && pin.y >= 0 && pin.y <= 1)).toBe(true);
    }
  });
});
