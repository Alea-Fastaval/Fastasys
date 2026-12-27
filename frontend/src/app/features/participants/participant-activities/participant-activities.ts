import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ParticipantActivity } from '@shared/types';
import { Card, Button } from '@shared/components';
import { TimeSpanPipe, TranslatePipe } from '@shared/pipes';
import { roomLabel } from '@features/resources/rooms/public-api';

// The Sted column: "room, location". The previous system writes "beskrivelse, skole" as is, so a room without a location ends in
// ", "; Fastasys trims that like the run form does (agreed 2026-11-13). A row without a room (a designer's schedule
// without a meeting room) is left empty; the previous system only printed ", " there because PHP read the name of a room that
// doesn't exist.
export function activityRoomText(activity: ParticipantActivity): string {
  return activity.roomName === null
    ? ''
    : roomLabel({ name: activity.roomName, location: activity.roomLocation ?? '' });
}

// The Aktiviteter box of the previous system participant page (visdeltager.phtml, .aktivitetboxen): one row per activity
// the participant has a seat on, with links to the activity and the run, plus the designer rows the previous system adds for
// board game designers (see ParticipantActivityDto in ParticipantsController). The previous system shows no table at all when
// there are no rows.
//
// The "Ret/slet" link opens the seat editor (the previous system deltager/updateaktivitet). The page decides whether it is shown:
// The previous system hides it when the participant is activity-locked. The previous system also links the room to its room page, which
// isn't ported.
@Component({
  selector: 'app-participant-activities',
  imports: [Button, Card, RouterLink, TimeSpanPipe, TranslatePipe],
  templateUrl: './participant-activities.html',
  styleUrl: './participant-activities.scss',
})
export class ParticipantActivitiesComponent {
  public readonly activities = input.required<ParticipantActivity[]>();
  public readonly participantId = input.required<number>();
  public readonly canEdit = input(false);
  public readonly roomText = activityRoomText;
}
