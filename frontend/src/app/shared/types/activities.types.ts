import { Run, RunSeatRole } from './runs.types';
import { ParticipantLanguage } from './participants.types';

// The "Tilmeldinger" table under a schedule on the activity page (see ScheduleSignupsDto in the API)
export interface ScheduleSignups {
  scheduleId: number;
  juniorSignupGroupId?: number | null;
  // Game masters first, then by priority. Rows with isOnTeam are hidden, like the previous system's "on-team".
  signups: SignupPoolRow[];
}

export interface SignupPoolRow {
  participantId: number;
  // "Fornavn Efternavn"
  name: string;
  role: RunSeatRole;
  priority: number;
  // The participant's current karma, as on the runs
  karma: number | null;
  // null when the birth date is unknown
  age: number | null;
  language: 'dk' | 'uk' | null;
  activityLanguages: ParticipantLanguage[];
  desiredActivities: number;
  // The heart: null for none, true for a filled one, false for an empty one
  desiredActivitiesReached: boolean | null;
  // "Andre kommentarer"; only sent to users who may edit participants
  note: string | null;
  isOnTeam: boolean;
  isBusy: boolean;
  isLocked: boolean;
  isDoubleBooked: boolean;
}

// Display order of the types (list grouping and type dropdown)
export const ACTIVITY_TYPES = ['Scenario', 'Quest', 'BoardGame', 'Junior', 'System'] as const;
export type ActivityType = (typeof ACTIVITY_TYPES)[number];

export const ACTIVITY_LANGUAGES = ['Danish', 'English', 'DanishAndEnglish'] as const;
export type ActivityLanguage = (typeof ACTIVITY_LANGUAGES)[number];

// Same option order as the previous system karmatype select
export const KARMA_TYPES = ['None', 'Small', 'Medium', 'Big'] as const;
export type KarmaType = (typeof KARMA_TYPES)[number];

export const AUTO_SIGNUP_CATEGORIES = ['None', 'All', 'Organizer', 'Author', 'Designer'] as const;
export type AutoSignupCategory = (typeof AUTO_SIGNUP_CATEGORIES)[number];

export interface ActivitySummary {
  id: number;
  title: string;
  titleEnglish: string;
  type: ActivityType;
  isHidden?: boolean;
  scheduleCount?: number;
  upcomingScheduleCount?: number;
}

export interface Activity {
  id: number;
  title: string;
  titleEnglish: string;
  author: string;
  type: ActivityType;
  descriptionDanish: string;
  descriptionEnglish: string;
  contentWarningsDanish?: string;
  contentWarningsEnglish?: string;
  teaserDanish: string;
  teaserEnglish: string;
  note: string;
  durationHours: number;
  minPlayersPerTeam: number;
  maxPlayersPerTeam: number;
  gameMastersPerTeam: number;
  price: number;
  maxSignups: number;
  minAge: number | null;
  maxAge?: number | null;
  juniorSharedSignupPerDay?: boolean;
  canSignUp: boolean;
  isHidden: boolean;
  isRoomExclusive: boolean;
  isTimeExclusive: boolean;
  isReplayable: boolean;
  playerLanguage: ActivityLanguage;
  gameMasterLanguage: ActivityLanguage;
  karmaType: KarmaType | null;
  autoSignupCategory: AutoSignupCategory;
  wordPressId: number;
  updatedAt: string;
  programmeVisible?: boolean;
  programmeYear?: number | null;
}

// The fields of the create and edit forms, which are the same
export interface ActivityFieldsDto {
  title: string;
  titleEnglish: string;
  author: string;
  type: ActivityType;
  descriptionDanish: string;
  descriptionEnglish: string;
  teaserDanish?: string;
  teaserEnglish?: string;
  programmeVisible?: boolean;
  programmeYear?: number;
  contentWarningsDanish?: string;
  contentWarningsEnglish?: string;
  note: string;
  durationHours: number;
  minPlayersPerTeam: number;
  maxPlayersPerTeam: number;
  gameMastersPerTeam: number;
  price: number;
  maxSignups: number;
  minAge: number | null;
  maxAge?: number | null;
  canSignUp: boolean;
  isHidden: boolean;
  isRoomExclusive: boolean;
  isTimeExclusive: boolean;
  isReplayable: boolean;
  playerLanguage: ActivityLanguage;
  gameMasterLanguage: ActivityLanguage;
  karmaType?: KarmaType;
  autoSignupCategory: AutoSignupCategory;
  wordPressId: number;
}

export type CreateActivityDto = ActivityFieldsDto;

export type UpdateActivityDto = ActivityFieldsDto;

export interface ScheduleBlockInput {
  startTime: string;
  endTime: string;
  roomId: number | null;
}

export interface ScheduleBlock extends ScheduleBlockInput {
  roomName: string | null;
}

// The previous system: afvikling. The room is the meeting room; each run has its own room.
export interface ActivitySchedule {
  id: number;
  activityId: number;
  startTime: string;
  endTime: string;
  roomId: number | null;
  roomName: string | null;
  runs: Run[];
  isCancelled: boolean;
  cancelledAt: string | null;
  briefingStartTime?: string | null;
  briefingRoomId?: number | null;
  briefingRoomName?: string | null;
  additionalBlocks?: ScheduleBlock[];
  showInSignup?: boolean;
  showInProgramme?: boolean;
  signupOnly?: boolean;
}

// Times are ISO instants; null room means no meeting room
export interface CreateScheduleDto {
  startTime: string;
  endTime: string;
  roomId: number | null;
  briefingEnabled?: boolean;
  briefingStartTime?: string | null;
  briefingRoomId?: number | null;
  showInSignup?: boolean;
  showInProgramme?: boolean;
  signupOnly?: boolean;
}

// The previous system aktivitet/editafvikling: the same fields as creating
export interface UpdateScheduleDto extends CreateScheduleDto {
  additionalBlocks?: ScheduleBlockInput[];
}
