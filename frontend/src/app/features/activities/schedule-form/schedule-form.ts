import { Component, OnInit, computed, signal, inject } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpStatusCode } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { forkJoin } from 'rxjs';
import { Activity, ActivitySchedule, BookingRoomOption, UpdateScheduleDto } from '@shared/types';
import { Notifications, Card, Button, Input, Select } from '@shared/components';
import { TranslationService } from '@shared/services';
import { TranslatePipe } from '@shared/pipes';
import { conventionLocalToIso, toConventionLocalInput } from '@shared/utils';
import type { ScheduleForm } from '../activity-detail/activity-detail';
import { bookingRoomOptions, shownRoom } from '../../resources/rooms/booking-room-options';
import { activityErrorKey } from '../activity-errors';

// The message after a failed delete. The API refuses a schedule with runs or signups with 409; "signups" says which.
export function deleteErrorKey(err: HttpErrorResponse): string {
  if (err.status !== HttpStatusCode.Conflict) return 'scheduleDeleteFailed';
  const reason = (err.error as { reason?: string } | null)?.reason;
  if (reason === 'ballots') return 'scheduleDeleteHasBallots';
  return reason === 'signups' ? 'scheduleDeleteHasSignups' : 'scheduleDeleteHasRuns';
}

// The previous system fills in the schedule's start and end (Copenhagen time) and selects its meeting room
export function toScheduleForm(schedule: ActivitySchedule): ScheduleForm {
  return {
    start: toConventionLocalInput(schedule.startTime),
    end: toConventionLocalInput(schedule.endTime),
    roomId: schedule.roomId,
  };
}

interface ScheduleEditorForm extends ScheduleForm {
  briefingEnabled: boolean;
  briefingStart: string;
  briefingRoomId: number | null;
}

// The previous system aktivitet/editafvikling/:id: (start, slut and mødelokale; Opdater, Fortryd and Slet) and its delete
// confirmation. Every outcome returns to the activity page.
@Component({
  selector: 'app-schedule-form',
  imports: [Select, Button, Input, FormsModule, Card, TranslatePipe],
  templateUrl: './schedule-form.html',
  styleUrl: './schedule-form.scss',
})
export class ScheduleFormComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly translation = inject(TranslationService);
  protected readonly shownRoom = shownRoom;
  protected readonly existingMeetingRoom = signal<string | null>(null);
  protected readonly existingBriefingRoom = signal<string | null>(null);
  private readonly notifications = inject(Notifications);

  public readonly activityTitle = signal('');
  public readonly form = signal<ScheduleEditorForm | null>(null);
  public readonly rooms = signal<BookingRoomOption[]>([]);
  protected readonly roomChoices = computed(() => {
    this.translation.translations();
    return bookingRoomOptions(this.rooms(), key => this.translation.translate(key));
  });
  public readonly notFound = signal(false);
  public readonly busy = signal(false);
  public readonly confirmingDelete = signal(false);
  public readonly isCancelled = signal(false);

  public activityId = '';
  public scheduleId = '';

  public ngOnInit(): void {
    this.activityId = this.route.snapshot.paramMap.get('id') ?? '';
    this.scheduleId = this.route.snapshot.paramMap.get('scheduleId') ?? '';

    forkJoin({
      activity: this.http.get<Activity>(`/api/activities/${this.activityId}`),
      schedule: this.http.get<ActivitySchedule>(this.scheduleUrl()),
    }).subscribe({
      next: ({ activity, schedule }) => {
        this.activityTitle.set(activity.title);
        this.existingMeetingRoom.set(schedule.roomName);
        this.existingBriefingRoom.set(schedule.briefingRoomName ?? null);
        this.isCancelled.set(schedule.isCancelled);
        this.form.set({
          ...toScheduleForm(schedule),
          briefingEnabled: !!schedule.briefingStartTime || schedule.briefingRoomId != null,
          briefingStart: schedule.briefingStartTime ? toConventionLocalInput(schedule.briefingStartTime) : '',
          briefingRoomId: schedule.briefingRoomId ?? null,
        });
        this.loadRooms();
      },
      error: () => this.notFound.set(true),
    });
  }

  public enableBriefing(enabled: boolean): void {
    const draft = this.form();
    if (!draft) return;
    const start = conventionLocalToIso(draft.start);
    const suggested = start ? toConventionLocalInput(new Date(Date.parse(start) - 30 * 60_000).toISOString()) : '';
    this.form.set({
      ...draft,
      briefingEnabled: enabled,
      briefingStart: enabled ? draft.briefingStart || suggested : draft.briefingStart,
    });
  }

  public briefingValid(draft: ScheduleEditorForm): boolean {
    if (!draft.briefingEnabled) return true;
    const occurrenceStart = conventionLocalToIso(draft.start);
    const briefingStart = conventionLocalToIso(draft.briefingStart);
    return draft.briefingRoomId !== null && !!briefingStart && !!occurrenceStart && briefingStart < occurrenceStart;
  }

  // The previous system returns to the activity with a success or an error message
  public submit(): void {
    const form = this.form();
    if (!form || this.busy()) return;

    const startTime = conventionLocalToIso(form.start);
    const endTime = conventionLocalToIso(form.end);
    if (!startTime || !endTime || startTime >= endTime) {
      this.notifications.showTranslated('error', 'activities.messages.invalidScheduleTimes');
      return;
    }

    if (!this.briefingValid(form)) {
      this.notifications.showTranslated('error', 'activities.editor.briefingHelp');
      return;
    }
    const dto: UpdateScheduleDto = {
      startTime,
      endTime,
      roomId: form.roomId,
      briefingEnabled: form.briefingEnabled,
      briefingStartTime: form.briefingEnabled ? conventionLocalToIso(form.briefingStart) : null,
      briefingRoomId: form.briefingEnabled ? form.briefingRoomId : null,
    };
    this.busy.set(true);
    this.http.put<ActivitySchedule>(this.scheduleUrl(), dto).subscribe({
      next: () => this.returnToActivity('success', 'scheduleUpdated'),
      error: err => {
        this.busy.set(false);
        this.notifications.showTranslated(
          'error',
          'activities.messages.' + activityErrorKey(err, 'scheduleUpdateFailed'),
        );
      },
    });
  }

  // The previous system "Fortryd" returns to the activity with "Afviklingen blev ikke opdateret."
  public cancel(): void {
    this.returnToActivity('error', 'scheduleNotUpdated');
  }

  public askDelete(): void {
    this.confirmingDelete.set(true);
  }

  // The previous system can't delete a schedule that has runs or signups and then shows a generic error page.
  // Here the message says why (agreed 2026-11-05 for runs, 2026-11-13 for signups).
  public confirmDelete(): void {
    this.busy.set(true);
    this.http.delete(this.scheduleUrl()).subscribe({
      next: () => this.returnToActivity('success', 'scheduleDeleted'),
      error: (err: HttpErrorResponse) => this.returnToActivity('error', deleteErrorKey(err)),
    });
  }

  // The previous system "Fortryd" on the delete confirmation returns to the activity, without a message
  public cancelDelete(): void {
    this.router.navigate(['/activities', this.activityId]);
  }

  private loadRooms(): void {
    this.http.get<BookingRoomOption[]>('/api/rooms/booking-options').subscribe({
      next: rooms => this.rooms.set(rooms),
      error: err =>
        this.notifications.showTranslated('error', 'activities.messages.' + activityErrorKey(err, 'roomOptionsFailed')),
    });
  }

  private returnToActivity(type: 'success' | 'error', key: string): void {
    this.notifications.showTranslated(type, 'activities.messages.' + key);
    this.router.navigate(['/activities', this.activityId]);
  }

  private scheduleUrl(): string {
    return `/api/activities/${this.activityId}/schedules/${this.scheduleId}`;
  }
}
