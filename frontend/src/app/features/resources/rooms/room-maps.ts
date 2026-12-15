import type { Room } from '@shared/types';

interface RoomMapPin {
  readonly label: string;
  readonly x: number;
  readonly y: number;
  readonly aliases?: readonly string[];
}
export interface RoomMap {
  readonly id: string;
  readonly name: string;
  readonly siteLabelKey: string;
  readonly path: string;
  readonly locationAliases: readonly string[];
  readonly pins: readonly RoomMapPin[];
}
export const roomMaps: readonly RoomMap[] = [
  {
    id: 'mariagerfjord-2026',
    name: 'Mariagerfjord Gymnasium',
    siteLabelKey: 'resources.roomSiteSchool',
    path: '/assets/room-maps/mariagerfjord-2026.png',
    locationAliases: ['mariagerfjord gymnasium', 'mariagerfjord gymnasie', 'mariagerfjord', 'gymnasiet', 'gymnasium'],
    pins: [
      { label: 'B34', x: 0.295, y: 0.695 },
      { label: 'C58', x: 0.296, y: 0.253 },
      { label: '2.08', x: 0.776, y: 0.222 },
      { label: 'Ottos Kaffekro', x: 0.471, y: 0.749, aliases: ['B24'] },
      { label: 'Stillerum', x: 0.397, y: 0.781, aliases: ['B27'] },
      { label: 'Ungdomssovesal', x: 0.87, y: 0.675 },
    ],
  },
  {
    id: 'hobro-2026',
    name: 'Hobro Idrætscenter',
    siteLabelKey: 'resources.roomSiteSportsCentre',
    path: '/assets/room-maps/hobro-2026.png',
    locationAliases: ['hobro idrætscenter', 'hobro idrætcenter', 'idrætscentret', 'idrætscenteret', 'idrætscenter'],
    pins: [
      { label: 'Bar', x: 0.504, y: 0.365, aliases: ['Fastaval Baren'] },
      { label: 'Ottos Stue', x: 0.617, y: 0.415 },
      { label: 'Svømmehal', x: 0.67, y: 0.524, aliases: ['Svømmehallen'] },
      { label: 'Skoven', x: 0.44, y: 0.68 },
      { label: 'Sovesal', x: 0.54, y: 0.794 },
    ],
  },
];

const key = (s: string) => s.trim().toLocaleLowerCase('da-DK');
const pinKey = (s: string) =>
  key(s)
    .replace(/^lokale\s+/, '')
    .replace(/[.\s]/g, '');

export function mapForRoom(room: Room): RoomMap | undefined {
  return mapForLocation(room.location);
}

export function mapForLocation(rawLocation: string): RoomMap | undefined {
  const location = key(rawLocation);
  return roomMaps.find(map =>
    map.locationAliases.some(
      alias => location === alias || (location.startsWith(alias) && /^\s*[,·:/–-]/.test(location.slice(alias.length))),
    ),
  );
}

export function markerForRoom(map: RoomMap, room: Room): RoomMapPin | undefined {
  if (mapForRoom(room)?.id !== map.id) return undefined;
  return map.pins.find(pin => [pin.label, ...(pin.aliases ?? [])].some(name => pinKey(name) === pinKey(room.name)));
}

export function roomForMarker(map: RoomMap, pin: RoomMapPin, rooms: readonly Room[]): Room | undefined {
  const candidates = rooms.filter(room => markerForRoom(map, room) === pin);
  return candidates.length === 1 ? candidates[0] : undefined;
}

export interface MarkerPosition {
  readonly id: string;
  readonly x: number;
  readonly y: number;
}

export interface RoomMapSnapshot {
  readonly id: string;
  readonly version: string | null;
  readonly imageVersion: string | null;
  readonly hasCustomImage: boolean;
  readonly hasCustomMarkers: boolean;
  readonly markers: readonly MarkerPosition[];
}

export function markerPositions(map: RoomMap, snapshot?: RoomMapSnapshot): readonly MarkerPosition[] {
  return snapshot?.hasCustomMarkers ? snapshot.markers : map.pins.map(({ label: id, x, y }) => ({ id, x, y }));
}

export interface RoomMarker<R extends Room> extends MarkerPosition {
  readonly room: R;
  readonly label: string;
  readonly unplaced: boolean;
}

// Unlocated rooms have a temporary pin at the top left. Only a pin the editor
// moves becomes a saved location; opening the map must not write coordinates.
const unplacedPosition = { x: 0.065, y: 0.15 } as const;

export function roomMarkers<R extends Room>(
  map: RoomMap,
  rooms: readonly R[],
  positions: readonly MarkerPosition[],
): RoomMarker<R>[] {
  const venueRooms = rooms.filter(room => mapForRoom(room)?.id === map.id);
  const positionById = new Map(positions.map(position => [position.id, position]));
  const references = new Map<number, MarkerPosition>();
  for (const reference of map.pins) {
    const position = positionById.get(reference.label);
    if (!position) continue;
    const room = roomForMarker(map, reference, venueRooms);
    if (room && !references.has(room.id)) references.set(room.id, position);
  }
  return venueRooms.map(room => {
    const id = `room:${room.id}`;
    const position = positionById.get(id) ?? references.get(room.id);
    return {
      ...(position ?? { id, ...unplacedPosition }),
      room,
      label: room.name,
      unplaced: !position,
    };
  });
}

export function movePosition(id: string, x: number, y: number, positions: readonly MarkerPosition[]) {
  const clamp = (value: number) => Math.round(Math.max(0, Math.min(1, value)) * 10000) / 10000;
  const moved = { id, x: clamp(x), y: clamp(y) };
  return positions.some(pin => pin.id === id)
    ? positions.map(pin => (pin.id === id ? moved : pin))
    : [...positions, moved];
}

// Ignore normal pointer jitter when selecting a pin. No grid, so placement remains precise.
export function roomPinDragStarted(dx: number, dy: number): boolean {
  return Math.hypot(dx, dy) >= 6;
}
