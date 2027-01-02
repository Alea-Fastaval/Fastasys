import { HttpErrorResponse, HttpStatusCode } from '@angular/common/http';
import { toConventionLocalInput } from '@shared/utils';

export function activityErrorKey(error: unknown, fallback: string): string {
  if (!(error instanceof HttpErrorResponse)) return fallback;
  const response = error.error as { code?: string; message?: string } | null;
  if (response?.code === 'signup_only_no_meeting_point') return 'signupOnlyNoMeetingPoint';
  if (response?.code === 'access_preview_read_only') return 'readOnlyPreview';
  if (error.status === HttpStatusCode.Forbidden) return 'editForbidden';
  if (error.status === HttpStatusCode.Unauthorized) return 'editSignInAgain';
  if (response?.code === 'invalid_additional_schedule_blocks') return 'invalidAdditionalScheduleBlocks';
  if (response?.code === 'additional_schedule_block_room_occupied') return 'additionalScheduleBlockRoomOccupied';
  if (response?.code === 'additional_schedule_block_participant_occupied')
    return 'additionalScheduleBlockParticipantOccupied';
  if (response?.code === 'hero_shift_overlap') return 'heroShiftOverlap';
  if (response?.code === 'briefing_room_not_bookable') return 'scheduleRoomNotBookable';
  switch (response?.message) {
    case 'Room is not bookable':
      return 'scheduleRoomNotBookable';
    case 'Start and end are required':
    case 'Start must be before end':
      return 'invalidScheduleTimes';
    case 'Unknown room':
      return 'unknownScheduleRoom';
    case 'The activity already has a schedule with that start and end':
      return 'duplicateScheduleTimes';
    case "Cannot restore schedule: a retained run's room is occupied":
      return 'restoreRoomOccupied';
    default:
      return fallback;
  }
}

export function heroConflictDetails(error: unknown): string[] {
  if (!(error instanceof HttpErrorResponse)) return [];
  const response = error.error as {
    code?: string;
    blockers?: { participantName: string; participantId: number; title: string; arrival: string; end: string }[];
  } | null;
  if (response?.code !== 'hero_shift_overlap' || !Array.isArray(response.blockers)) return [];
  return response.blockers.map(
    blocker =>
      `${blocker.participantName} (#${blocker.participantId}): ${blocker.title}, ${toConventionLocalInput(blocker.arrival).replace('T', ' ')} – ${toConventionLocalInput(blocker.end).replace('T', ' ')}`,
  );
}
