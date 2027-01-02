import { Component, OnInit, computed, signal, inject } from '@angular/core';
import { HttpErrorResponse, HttpStatusCode } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { forkJoin } from 'rxjs';
import { ActivitySchedule, BookingRoomOption, ScheduleBlockInput, UpdateScheduleDto } from '@shared/types';
import { Notifications, Card, Button, Input, Select, Checkbox } from '@shared/components';
import { AuthService, TranslationService } from '@shared/services';
import { TranslatePipe } from '@shared/pipes';
import { conventionLocalToIso, toConventionLocalInput } from '@shared/utils';
import type { ScheduleForm } from '../activity-detail/activity-detail';
import { bookingRoomOptions, shownRoom, RoomCatalogApi } from '@features/resources/rooms/public-api';
import { ActivityApi } from '../activity-api';
import { activityErrorKey, heroConflictDetails } from '../activity-errors';
import { setScheduleVisibility } from '../schedule-visibility';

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

interface BlockDraft {
  key: number;
  start: string;
  end: string;
  roomId: number | null;
  roomName: string | null;
}

interface ScheduleEditorForm extends ScheduleForm {
  additionalBlocks: BlockDraft[];
  briefingEnabled: boolean;
  briefingStart: string;
  briefingRoomId: number | null;
}

// The previous system aktivitet/editafvikling/:id: (start, slut and mødelokale; Opdater, Fortryd and Slet) and its delete
// confirmation. Every outcome returns to the activity page.
@Component({
  selector: 'app-schedule-form',
  imports: [Select, Button, Input, FormsModule, Card, TranslatePipe, Checkbox],
  templateUrl: './schedule-form.html',
  styleUrl: './schedule-form.scss',
})
export class ScheduleFormComponent implements OnInit {
  private readonly api = inject(ActivityApi);
  private readonly roomsApi = inject(RoomCatalogApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly translation = inject(TranslationService);
  protected readonly shownRoom = shownRoom;
  protected readonly existingMeetingRoom = signal<string | null>(null);
  protected readonly existingBriefingRoom = signal<string | null>(null);
  private readonly notifications = inject(Notifications);
  private readonly auth = inject(AuthService);
  public readonly mayPublishProgramme = computed(() => this.auth.hasPrivilege('programme_publish'));
  public readonly isSystemActivity = signal(false);
  private initialSignupVisibility = true;
  private initialProgrammeVisibility = true;
  private initialSignupOnly = false;
  protected readonly setScheduleVisibility = setScheduleVisibility;

  public readonly activityTitle = signal('');
  public readonly form = signal<ScheduleEditorForm | null>(null);
  public readonly rooms = signal<BookingRoomOption[]>([]);
  protected readonly roomChoices = computed(() => {
    this.translation.translations();
    return bookingRoomOptions(this.rooms(), key => this.translation.translate(key));
  });
  public readonly notFound = signal(false);
  public readonly busy = signal(false);
  public readonly heroBlockers = signal<string[]>([]);
  public readonly confirmingDelete = signal(false);
  public readonly isCancelled = signal(false);

  protected readonly maxAdditionalBlocks = 10;
  private nextBlockKey = 0;
  private hadAdditionalBlocks = false;

  public activityId = '';
  public scheduleId = '';

  public ngOnInit(): void {
    this.activityId = this.route.snapshot.paramMap.get('id') ?? '';
    this.scheduleId = this.route.snapshot.paramMap.get('scheduleId') ?? '';

    forkJoin({
      activity: this.api.get(this.activityId),
      schedule: this.api.schedule(this.activityId, this.scheduleId),
    }).subscribe({
      next: ({ activity, schedule }) => {
        this.activityTitle.set(activity.title);
        this.isSystemActivity.set(activity.type === 'System');
        this.initialSignupVisibility = schedule.showInSignup ?? true;
        this.initialProgrammeVisibility = schedule.showInProgramme ?? true;
        this.initialSignupOnly = schedule.signupOnly ?? false;
        this.existingMeetingRoom.set(schedule.roomName);
        this.existingBriefingRoom.set(schedule.briefingRoomName ?? null);
        this.isCancelled.set(schedule.isCancelled);
        this.hadAdditionalBlocks = (schedule.additionalBlocks?.length ?? 0) > 0;
        this.form.set({
          ...toScheduleForm(schedule),
          showInSignup: this.initialSignupVisibility,
          showInProgramme: this.initialProgrammeVisibility,
          signupOnly: this.initialSignupOnly,
          additionalBlocks: (schedule.additionalBlocks ?? []).map(block => ({
            key: ++this.nextBlockKey,
            start: toConventionLocalInput(block.startTime),
            end: toConventionLocalInput(block.endTime),
            roomId: block.roomId,
            roomName: block.roomName,
          })),
          briefingEnabled: !!schedule.briefingStartTime || schedule.briefingRoomId != null,
          briefingStart: schedule.briefingStartTime ? toConventionLocalInput(schedule.briefingStartTime) : '',
          briefingRoomId: schedule.briefingRoomId ?? null,
        });
        this.loadRooms();
      },
      error: () => this.notFound.set(true),
    });
  }

  public addBlock(): void {
    this.form.update(draft =>
      !draft || draft.additionalBlocks.length >= this.maxAdditionalBlocks
        ? draft
        : {
            ...draft,
            additionalBlocks: [
              ...draft.additionalBlocks,
              { key: ++this.nextBlockKey, start: '', end: '', roomId: null, roomName: null },
            ],
          },
    );
  }

  public removeBlock(key: number): void {
    this.form.update(
      draft =>
        draft && {
          ...draft,
          additionalBlocks: draft.additionalBlocks.filter(block => block.key !== key),
        },
    );
  }

  public blockTimesInvalid(draft: ScheduleEditorForm): boolean {
    return draft.additionalBlocks.length > 0 && this.resolveBlocks(draft) === null;
  }

  private resolveBlocks(draft: ScheduleEditorForm): ScheduleBlockInput[] | null {
    if (draft.additionalBlocks.length > this.maxAdditionalBlocks) return null;
    const mainEnd = conventionLocalToIso(draft.end);
    if (!mainEnd) return null;
    const blocks: ScheduleBlockInput[] = [];
    for (const block of draft.additionalBlocks) {
      const startTime = conventionLocalToIso(block.start);
      const endTime = conventionLocalToIso(block.end);
      if (!startTime || !endTime || startTime < mainEnd || startTime >= endTime) return null;
      blocks.push({ startTime, endTime, roomId: block.roomId });
    }
    blocks.sort((a, b) => a.startTime.localeCompare(b.startTime));
    return blocks.some((block, index) => index > 0 && block.startTime < blocks[index - 1].endTime) ? null : blocks;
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
    const blocks = this.resolveBlocks(form);
    if (blocks === null) {
      this.notifications.showTranslated('error', 'activities.editor.additionalBlocksInvalid');
      return;
    }
    const dto: UpdateScheduleDto = {
      startTime,
      endTime,
      roomId: form.signupOnly ? null : form.roomId,
      briefingEnabled: form.briefingEnabled,
      ...(blocks.length || this.hadAdditionalBlocks ? { additionalBlocks: blocks } : {}),
      briefingStartTime: form.briefingEnabled ? conventionLocalToIso(form.briefingStart) : null,
      briefingRoomId: form.briefingEnabled ? form.briefingRoomId : null,
    };
    if ((form.signupOnly ?? false) !== this.initialSignupOnly) dto.signupOnly = form.signupOnly ?? false;
    if (form.showInSignup !== undefined && form.showInSignup !== this.initialSignupVisibility)
      dto.showInSignup = form.showInSignup;
    if (
      this.mayPublishProgramme() &&
      !this.isSystemActivity() &&
      form.showInProgramme !== undefined &&
      form.showInProgramme !== this.initialProgrammeVisibility
    )
      dto.showInProgramme = form.showInProgramme;
    this.heroBlockers.set([]);
    this.busy.set(true);
    this.api.updateSchedule(this.activityId, this.scheduleId, dto).subscribe({
      next: () => this.returnToActivity('success', 'scheduleUpdated'),
      error: err => {
        this.busy.set(false);
        this.heroBlockers.set(heroConflictDetails(err));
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
    this.api.deleteSchedule(this.activityId, this.scheduleId).subscribe({
      next: () => this.returnToActivity('success', 'scheduleDeleted'),
      error: (err: HttpErrorResponse) => this.returnToActivity('error', deleteErrorKey(err)),
    });
  }

  // The previous system "Fortryd" on the delete confirmation returns to the activity, without a message
  public cancelDelete(): void {
    this.router.navigate(['/activities', this.activityId]);
  }

  private loadRooms(): void {
    this.roomsApi.bookingOptions().subscribe({
      next: rooms => this.rooms.set(rooms),
      error: err =>
        this.notifications.showTranslated('error', 'activities.messages.' + activityErrorKey(err, 'roomOptionsFailed')),
    });
  }

  private returnToActivity(type: 'success' | 'error', key: string): void {
    this.notifications.showTranslated(type, 'activities.messages.' + key);
    this.router.navigate(['/activities', this.activityId]);
  }
}
