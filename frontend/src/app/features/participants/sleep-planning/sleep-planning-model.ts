export type AssignmentState = 'assigned' | 'notStaying' | 'pending';

export interface LodgingRoom {
  id: number;
  name: string;
  location: string;
  capacity: number;
  roomType?: string | null;
  isDefault?: boolean;
}

export interface LodgingParticipant {
  id: number;
  name: string;
  age: number | null;
  notes?: string | null;
  signupNote?: string | null;
  requestedNights: string[];
  preferredRoomTypes: string[];
  allowStandardFallback: boolean;
  groupId: number | null;
}

export interface Assignment {
  participantId: number;
  date: string;
  roomId: number | null;
  state: AssignmentState;
}

export interface CapacityConflict {
  roomId: number;
  date: string;
  capacity: number;
  assigned: number;
  over: number;
}

export interface LodgingSnapshot {
  nights: string[];
  rooms: LodgingRoom[];
  participants: LodgingParticipant[];
  assignments: Assignment[];
  conflicts: CapacityConflict[];
}

export interface CapacityRow {
  room: LodgingRoom;
  date: string;
  saved: number;
  proposed: number;
  delta: number;
  remaining: number;
  blocking: boolean;
}

export type RoomChoice = number | 'pending' | 'notStaying';
export const assignmentKey = (participantId: number, date: string): string => participantId + ':' + date;
export const capacityKey = (roomId: number, date: string): string => roomId + ':' + date;
export const choiceOf = (value: Assignment | undefined): RoomChoice =>
  value?.state === 'assigned' && value.roomId !== null
    ? value.roomId
    : value?.state === 'notStaying'
      ? 'notStaying'
      : 'pending';

export function assignmentsByNight(items: readonly Assignment[]): Map<string, Assignment> {
  return new Map(items.map(item => [assignmentKey(item.participantId, item.date), item]));
}

function occupancy(items: Iterable<Assignment>): Map<string, number> {
  const values = new Map<string, number>();
  for (const { state, roomId, date } of items) {
    if (state !== 'assigned' || roomId === null) continue;
    const key = capacityKey(roomId, date);
    values.set(key, (values.get(key) ?? 0) + 1);
  }
  return values;
}

/** One effective row per participant/night. A move frees their old room before it fills the new one. */
export function projectCapacity(snapshot: LodgingSnapshot, changes: readonly Assignment[]): CapacityRow[] {
  const saved = occupancy(snapshot.assignments);
  const effective = assignmentsByNight(snapshot.assignments);
  const newOccupants = new Set<string>();
  for (const change of changes) {
    const key = assignmentKey(change.participantId, change.date);
    if (change.state === 'assigned' && change.roomId !== null && choiceOf(effective.get(key)) !== change.roomId) {
      newOccupants.add(capacityKey(change.roomId, change.date));
    }
    effective.set(key, change);
  }
  const proposed = occupancy(effective.values());
  return snapshot.nights.flatMap(date =>
    snapshot.rooms.map(room => {
      const key = capacityKey(room.id, date);
      const oldCount = saved.get(key) ?? 0;
      const newCount = proposed.get(key) ?? 0;
      return {
        room,
        date,
        saved: oldCount,
        proposed: newCount,
        delta: newCount - oldCount,
        remaining: room.capacity - newCount,
        blocking: newCount > room.capacity && newOccupants.has(key),
      };
    }),
  );
}

export function nightsWithCompany(members: readonly LodgingParticipant[], dates: readonly string[]): string[] {
  return dates.filter(date => members.filter(participant => participant.requestedNights.includes(date)).length >= 2);
}

export function choiceToAssignment(participantId: number, date: string, choice: RoomChoice): Assignment {
  return typeof choice === 'number'
    ? { participantId, date, roomId: choice, state: 'assigned' }
    : { participantId, date, roomId: null, state: choice };
}
