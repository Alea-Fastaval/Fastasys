import { ActivityType } from './activities.types';

// The previous system pladser.type: spiller, spilleder
export const RUN_SEAT_ROLES = ['Player', 'GameMaster'] as const;
export type RunSeatRole = (typeof RUN_SEAT_ROLES)[number];

export interface RunSeat {
  seatNumber: number;
  participantId: number;
  participantName: string;
  karma: number | null;
  role: RunSeatRole;
}

// The previous system: hold
export interface Run {
  isCancelled: boolean;
  id: number;
  number: number;
  scheduleId: number;
  activityId: number;
  activityTitle: string;
  activityType?: ActivityType;
  startTime: string;
  endTime: string;
  roomId: number;
  roomName: string;
  needsPlayers: boolean;
  needsGameMasters: boolean;
  canUsePlayers: boolean;
  seats: RunSeat[];
}

export interface RunSummary {
  isCancelled: boolean;
  id: number;
  number: number;
  activityId: number;
  activityTitle: string;
  activityType: ActivityType;
  startTime: string;
  endTime: string;
  roomId: number;
  roomName: string;
  needsPlayers: boolean;
  needsGameMasters: boolean;
  playerCount?: number;
  gameMasterCount?: number;
}

export interface RunRoom {
  id: number;
  name: string;
  location: string;
}

export interface CreateRunDto {
  scheduleId: number;
  roomId: number;
}

export interface UpdateRunDto {
  roomId: number;
}

export interface CreateRunSeatDto {
  participantId: number;
  role: RunSeatRole;
  signupRole?: RunSeatRole;
  requireEligibleSignup?: boolean;
}
