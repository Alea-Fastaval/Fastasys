import type { SelectOption } from '@shared/components';
import type { BookingRoomOption, RunRoom } from '@shared/types';
import { mapForLocation, roomMaps } from './room-maps';

export function bookingRoomOptions(
  rooms: readonly BookingRoomOption[],
  translate: (key: string) => string,
): SelectOption<number>[] {
  const collator = new Intl.Collator('da', { numeric: true, sensitivity: 'base' });
  return rooms
    .map(room => {
      const site = mapForLocation(room.location ?? '');
      return {
        value: room.id,
        label: room.name,
        groupLabel: site ? translate(site.siteLabelKey) : translate('activityLists.otherRoomLocation'),
        order: site ? roomMaps.indexOf(site) : roomMaps.length,
      };
    })
    .sort((a, b) => a.order - b.order || collator.compare(a.label, b.label) || a.value - b.value)
    .map(({ value, label, groupLabel }) => ({ value, label, groupLabel }));
}

export function shownRoom(choices: readonly BookingRoomOption[], roomId: number | null | undefined): number | null {
  return choices.some(room => room.id === roomId) ? (roomId ?? null) : null;
}

// The previous system shows a room as trim("beskrivelse, omraade, skole", ' ,'); Fastasys rooms have a name and a location
export function roomLabel(room: Pick<RunRoom, 'name' | 'location'>): string {
  return `${room.name}, ${room.location}`.replace(/^[ ,]+|[ ,]+$/g, '');
}
