import { describe, expect, it } from 'vitest';
import type { Room } from '@shared/types';
import {
  mapForRoom,
  markerForRoom,
  markerPositions,
  movePosition,
  roomForMarker,
  roomMaps,
  roomPinDragStarted,
} from './room-maps';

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

describe('venue map marker drafts', () => {
  const snapshot = {
    id: roomMaps[0].id,
    version: 'a',
    imageVersion: null,
    hasCustomImage: false,
    hasCustomMarkers: true,
    markers: [{ id: 'B34', x: 0.3, y: 0.7 }],
  };

  it('updates just the draft and keeps coordinates normalized', () => {
    const saved = markerPositions(roomMaps[0], snapshot);
    expect(movePosition('B34', 1.15, -0.02, saved)).toEqual([{ id: 'B34', x: 1, y: 0 }]);
    expect(saved).toEqual([{ id: 'B34', x: 0.3, y: 0.7 }]);
  });

  it('keeps saved markers and untouched defaults when a drawing is replaced', () => {
    const replacement = { ...snapshot, imageVersion: 'b', hasCustomImage: true };
    expect(markerPositions(roomMaps[0], replacement)).toEqual(snapshot.markers);
    expect(markerPositions(roomMaps[0], { ...replacement, hasCustomMarkers: false })).toEqual(
      markerPositions(roomMaps[0]),
    );
    expect(markerPositions(roomMaps[0], { ...replacement, markers: [] })).toEqual([]);
  });
});

it('ignores a click-sized drag but accepts clear pointer movement', () => {
  expect(roomPinDragStarted(0, 0)).toBe(false);
  expect(roomPinDragStarted(2, 4)).toBe(false);
  expect(roomPinDragStarted(-6, 0)).toBe(true);
  expect(roomPinDragStarted(5, 5)).toBe(true);
});
