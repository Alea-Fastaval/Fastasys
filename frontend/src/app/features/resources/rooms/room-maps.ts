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
  readonly path: string;
  readonly locationAliases: readonly string[];
  readonly pins: readonly RoomMapPin[];
}
export const roomMaps: readonly RoomMap[] = [
  {
    id: 'mariagerfjord-2026',
    name: 'Mariagerfjord Gymnasium',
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
  const location = key(room.location);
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
