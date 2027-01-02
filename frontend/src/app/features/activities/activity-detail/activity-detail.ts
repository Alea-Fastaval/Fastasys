import { Component, DestroyRef, OnInit, signal, inject, computed } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable, concatMap, map, of, switchMap } from 'rxjs';
import {
  Activity,
  ActivitySchedule,
  CreateRunDto,
  CreateRunSeatDto,
  CreateScheduleDto,
  KARMA_TYPES,
  KarmaType,
  BookingRoomOption,
  Run,
  RunSeat,
  RunSeatRole,
  ScheduleSignups,
  SignupPoolRow,
} from '@shared/types';
import {
  NotificationOutlet,
  Badge,
  Icon,
  Card,
  Button,
  Checkbox,
  Input,
  Select,
  SelectChoice,
  Modal,
  Tooltip,
} from '@shared/components';
import { TimeSpanPipe, TranslatePipe } from '@shared/pipes';
import { TEAM_ASSIGNMENT_EDIT, canManageActivity, canReadActivityRoster } from '@shared/types/module-privileges';
import { AuthService, TranslationService } from '@shared/services';
import { conventionLocalToIso, formatClock, formatDkk, toConventionLocalInput, toConventionTime } from '@shared/utils';
import { bookingRoomOptions, RoomCatalogApi } from '@features/resources/rooms/public-api';
import { RunApi } from '../run-api';
import { ActivityApi, JuniorSignupDay } from '../activity-api';
import { activityErrorKey, heroConflictDetails } from '../activity-errors';
import { DragItem, SeatChange, canDragSeat, seatChangeForDrop, visibleRows } from './signup-pool';

const seatNameOrder = new Intl.Collator('da', { sensitivity: 'base', numeric: true });

export function sortedTeamSeats(seats: readonly RunSeat[]): RunSeat[] {
  return [...seats].sort(
    (a, b) =>
      Number(b.role === 'GameMaster') - Number(a.role === 'GameMaster') ||
      seatNameOrder.compare(a.participantName, b.participantName) ||
      a.seatNumber - b.seatNumber,
  );
}

// datetime-local values in Copenhagen time
export interface ScheduleForm {
  start: string;
  end: string;
  roomId: number | null;
  briefingEnabled?: boolean;
  briefingStart?: string;
  briefingRoomId?: number | null;
  showInSignup?: boolean;
  showInProgramme?: boolean;
}

interface Assignment {
  scheduleId: number;
  participantId: number;
  signupRole: RunSeatRole;
}

export interface PageMessage {
  type: 'success' | 'error';
  // Full translation key
  key: string;
}

@Component({
  selector: 'app-activity-detail',
  imports: [
    NotificationOutlet,
    Badge,
    Icon,
    Modal,
    Tooltip,
    Select,
    SelectChoice,
    Button,
    Checkbox,
    Input,
    FormsModule,
    RouterLink,
    Card,
    TimeSpanPipe,
    TranslatePipe,
  ],
  templateUrl: './activity-detail.html',
  styleUrl: './activity-detail.scss',
})
export class ActivityDetailComponent implements OnInit {
  private readonly runApi = inject(RunApi);
  private readonly api = inject(ActivityApi);
  private readonly roomsApi = inject(RoomCatalogApi);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly translation = inject(TranslationService);
  protected priceText(amount: number): string {
    return formatDkk(amount, this.translation.currentLang());
  }
  private readonly auth = inject(AuthService);
  public readonly canManage = computed(() => canManageActivity(this.auth, this.activity()?.type));
  public readonly mayPublishProgramme = computed(() => this.auth.hasPrivilege('programme_publish'));
  public readonly isSystemActivity = computed(() => this.activity()?.type === 'System');

  public readonly activity = signal<Activity | null>(null);
  public readonly mayReadRoster = computed(() => canReadActivityRoster(this.auth));
  public readonly contentWarnings = computed(() => {
    const activity = this.activity();
    if (!activity) return null;
    const preferred = this.translation.currentLang();
    const fallback = preferred === 'da' ? 'en' : 'da';
    for (const language of [preferred, fallback]) {
      const value = language === 'da' ? activity.contentWarningsDanish : activity.contentWarningsEnglish;
      const lines =
        value
          ?.split(/\r\n?|\n/)
          .map(line => line.trim())
          .filter(Boolean) ?? [];
      if (lines.length > 0) return { language, lines };
    }
    return null;
  });
  public readonly cover = signal<{ url: string; altText: string } | null>(null);
  public readonly notFound = signal(false);
  public readonly schedules = signal<ActivitySchedule[]>([]);
  public readonly rooms = signal<BookingRoomOption[]>([]);
  protected readonly roomChoices = computed(() => {
    this.translation.translations();
    return bookingRoomOptions(this.rooms(), key => this.translation.translate(key));
  });
  public readonly scheduleForm = signal<ScheduleForm | null>(null);
  public readonly assignment = signal<Assignment | null>(null);
  public readonly assignmentRunId = signal<number | null>(null);
  public readonly assignmentError = signal<string | null>(null);
  public readonly assigning = signal(false);
  public readonly heroBlockers = signal<string[]>([]);
  public readonly mayPlaceTeams = computed(() => this.auth.hasPrivilege(...TEAM_ASSIGNMENT_EDIT));
  public readonly canAssign = computed(() => this.mayPlaceTeams() && !this.auth.accessPreview());
  protected readonly karmaTypes = KARMA_TYPES;
  protected readonly pendingKarma = signal<KarmaType | null>(null);
  protected readonly savingKarma = signal(false);
  protected readonly selectedKarma = computed(() => this.pendingKarma() ?? this.activity()?.karmaType ?? null);

  protected saveKarma(): void {
    const activity = this.activity();
    const karmaType = this.selectedKarma();
    if (!activity || !karmaType || activity.karmaType === karmaType || !this.canAssign() || this.savingKarma()) return;

    this.savingKarma.set(true);
    this.api
      .setKarma(activity.id, karmaType)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          this.activity.update(current => (current ? { ...current, karmaType: result.karmaType } : null));
          this.pendingKarma.set(null);
          this.savingKarma.set(false);
          this.show('success', 'activities.messages.updated');
          this.loadSchedules();
        },
        error: err => {
          this.savingKarma.set(false);
          this.show('error', 'activities.messages.' + activityErrorKey(err, 'updateFailed'));
        },
      });
  }

  public readonly assignmentSignup = computed(() => {
    const assignment = this.assignment();
    return assignment
      ? this.allRows(assignment.scheduleId).find(
          row => row.participantId === assignment.participantId && row.role === assignment.signupRole,
        )
      : undefined;
  });
  public readonly assignmentRuns = computed(() => {
    const assignment = this.assignment();
    const signup = this.assignmentSignup();
    const schedule = this.schedules().find(item => item.id === assignment?.scheduleId);
    return schedule && signup ? this.eligibleGroupRuns(schedule, signup) : [];
  });
  public readonly pendingRun = signal<ActivitySchedule | null>(null);
  public readonly runRoomId = signal<number | null>(null);
  public readonly runRooms = signal<BookingRoomOption[]>([]);
  public readonly loadingRunRooms = signal(false);
  public readonly creatingRun = signal(false);
  public readonly runError = signal<string | null>(null);
  protected readonly runRoomChoices = computed(() => {
    this.translation.translations();
    return bookingRoomOptions(this.runRooms(), key => this.translation.translate(key));
  });

  public readonly pendingCancellation = signal<ActivitySchedule | null>(null);
  public readonly message = signal<PageMessage | null>(null);
  public readonly busy = signal(false);

  // The "Tilmeldinger" tables, one per schedule
  public readonly signups = signal<ScheduleSignups[]>([]);
  public readonly dragging = signal<DragItem | null>(null);
  public readonly hoveredRunId = signal<number | null>(null);
  // "scheduleId-participantId" of a rejected seat move, for the red flash
  public readonly failed = signal<string | null>(null);

  private activityId = '';
  private dropHandled = false;

  public ngOnInit(): void {
    this.activityId = this.route.snapshot.paramMap.get('id') ?? '';
    this.destroyRef.onDestroy(() => {
      const current = this.cover();
      if (current) URL.revokeObjectURL(current.url);
    });
    this.api.get(this.activityId).subscribe({
      next: data => {
        this.activity.set(data);
        this.loadArtwork();
        this.loadSchedules();
      },
      error: () => this.notFound.set(true),
    });
  }

  private loadArtwork(): void {
    this.api
      .artwork(this.activityId)
      .pipe(
        switchMap(metadata =>
          this.api.artworkContent(this.activityId).pipe(map(blob => ({ blob, altText: metadata.altText }))),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: ({ blob, altText }) => this.cover.set({ url: URL.createObjectURL(blob), altText }),
        // Artwork is optional. A missing or unreadable image must not block planning.
        error: () => this.cover.set(null),
      });
  }

  public briefingClock(instant: string): string {
    this.translation.translations();
    const local = toConventionTime(instant);
    return `${this.translation.translate(`common.weekdays.${local.weekday}`)} ${formatClock(local)}`;
  }

  // A room must be chosen explicitly for a new occurrence.
  public openScheduleForm(): void {
    if (!this.canManage() || this.busy() || this.scheduleForm()) return;
    const draft: ScheduleForm = {
      start: '',
      end: '',
      roomId: null,
      showInSignup: true,
      showInProgramme: this.mayPublishProgramme(),
    };
    this.scheduleForm.set(draft);
    this.roomsApi.bookingOptions().subscribe({
      next: rooms => this.rooms.set(rooms),
      error: err => this.show('error', 'activities.messages.' + activityErrorKey(err, 'roomOptionsFailed')),
    });
  }

  public setBriefingEnabled(enabled: boolean): void {
    const form = this.scheduleForm();
    if (!form) return;
    const start = conventionLocalToIso(form.start);
    const suggested = start ? toConventionLocalInput(new Date(Date.parse(start) - 30 * 60_000).toISOString()) : '';
    this.scheduleForm.set({ ...form, briefingEnabled: enabled, briefingStart: form.briefingStart || suggested });
  }

  public cancelScheduleForm(): void {
    if (!this.busy()) this.scheduleForm.set(null);
  }

  public createSchedule(): void {
    const form = this.scheduleForm();
    if (!form || !this.canManage() || this.busy()) return;

    const startTime = conventionLocalToIso(form.start);
    const endTime = conventionLocalToIso(form.end);
    if (!startTime || !endTime || startTime >= endTime) {
      this.show('error', 'activities.messages.invalidScheduleTimes');
      return;
    }
    if (form.roomId === null) {
      this.show('error', 'activities.messages.scheduleRoomRequired');
      return;
    }

    const dto: CreateScheduleDto = { startTime, endTime, roomId: form.roomId };
    if (form.showInSignup === false) dto.showInSignup = false;
    if (this.mayPublishProgramme() && !this.isSystemActivity()) dto.showInProgramme = form.showInProgramme ?? true;
    if (form.briefingEnabled) {
      const briefingStartTime = conventionLocalToIso(form.briefingStart || '');
      if (!briefingStartTime || Date.parse(briefingStartTime) >= Date.parse(startTime) || !form.briefingRoomId) {
        this.show('error', 'activities.detailFlow.briefingInvalid');
        return;
      }
      dto.briefingEnabled = true;
      dto.briefingRoomId = form.briefingRoomId;
      dto.briefingStartTime = briefingStartTime;
    }
    this.busy.set(true);
    this.api.createSchedule(this.activityId, dto).subscribe({
      next: () => {
        this.scheduleForm.set(null);
        this.show('success', 'activities.messages.scheduleCreated');
        this.loadSchedules();
      },
      error: err => this.show('error', 'activities.messages.' + activityErrorKey(err, 'scheduleCreateFailed')),
    });
  }

  public openRunForm(schedule: ActivitySchedule): void {
    if (!this.canAssign() || this.busy() || this.pendingRun() || schedule.isCancelled) return;
    const pending = { ...schedule };
    this.pendingRun.set(pending);
    this.runRoomId.set(null);
    this.runError.set(null);
    this.loadRunRooms(pending);
  }

  public closeRunForm(): void {
    if (!this.creatingRun()) this.pendingRun.set(null);
  }

  private loadRunRooms(schedule: ActivitySchedule): void {
    this.runRooms.set([]);
    this.loadingRunRooms.set(true);
    this.runApi
      .scheduleRooms(schedule.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: rooms => {
          if (this.pendingRun() !== schedule) return;
          this.runRooms.set(rooms);
          this.loadingRunRooms.set(false);
        },
        error: () => {
          if (this.pendingRun() !== schedule) return;
          this.loadingRunRooms.set(false);
          this.runError.set('runs.roomPicker.loadFailed');
        },
      });
  }

  public createRun(): void {
    const schedule = this.pendingRun();
    const roomId = this.runRoomId();
    if (
      !this.canAssign() ||
      !schedule ||
      roomId === null ||
      this.loadingRunRooms() ||
      this.creatingRun() ||
      !this.runRooms().some(room => room.id === roomId)
    )
      return;
    const dto: CreateRunDto = { scheduleId: schedule.id, roomId };
    this.creatingRun.set(true);
    this.runError.set(null);
    this.runApi
      .create(dto)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.creatingRun.set(false);
          this.closeRunForm();
          this.show('success', 'runs.roomPicker.created');
          this.loadSchedules();
        },
        error: (err: HttpErrorResponse) => {
          this.creatingRun.set(false);
          if (err.status === 409 && err.error?.code === 'run_room_unavailable') {
            this.runError.set('runs.roomPicker.unavailable');
            this.runRoomId.set(null);
            this.loadRunRooms(schedule);
          } else {
            this.runError.set('runs.messages.createFailed');
          }
        },
      });
  }

  public setCancellation(schedule: ActivitySchedule): void {
    if (!this.canManage() || this.busy()) return;
    this.pendingCancellation.set(schedule);
  }

  public dismissCancellation(): void {
    if (!this.busy()) this.pendingCancellation.set(null);
  }

  public confirmCancellation(): void {
    const schedule = this.pendingCancellation();
    if (!schedule || !this.canManage() || this.busy()) return;
    this.pendingCancellation.set(null);
    const isCancelled = !schedule.isCancelled;
    this.heroBlockers.set([]);
    this.busy.set(true);
    this.api.setCancellation(this.activityId, schedule.id, isCancelled).subscribe({
      next: () => {
        this.message.set({
          type: 'success',
          key: isCancelled ? 'activities.messages.scheduleCancelled' : 'activities.messages.scheduleRestored',
        });
        this.loadSchedules();
      },
      error: err => {
        this.heroBlockers.set(heroConflictDetails(err));
        this.show(
          'error',
          'activities.messages.' +
            activityErrorKey(err, isCancelled ? 'scheduleCancelFailed' : 'scheduleRestoreFailed'),
        );
      },
    });
  }

  // The previous system "Slet hold" deletes an empty run straight away; with participants it asks first and then removes
  // their seats too
  public deleteRun(run: Run): void {
    if (!this.canAssign() || this.busy()) return;
    const removeParticipants = run.seats.length > 0;
    if (removeParticipants && !confirm(this.translation.translate('runs.messages.deleteWithParticipants'))) {
      return;
    }

    this.busy.set(true);
    this.runApi.remove(run.id, removeParticipants).subscribe({
      next: () => {
        this.message.set(null);
        this.loadSchedules();
      },
      error: () => this.show('error', 'runs.messages.deleteFromActivityFailed'),
    });
  }

  public removeSeat(run: Run, seat: RunSeat): void {
    if (!this.canAssign() || this.busy() || this.assigning()) return;

    this.busy.set(true);
    this.runApi
      .removeSeat(run.id, seat.participantId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.message.set({ type: 'success', key: 'activities.detailFlow.assignment.removed' });
          this.loadSchedules();
        },
        error: err => {
          const key = activityErrorKey(err, 'removeFailed');
          this.show(
            'error',
            key === 'removeFailed' ? 'runs.messages.participantRemoveFailed' : 'activities.messages.' + key,
          );
        },
      });
  }

  protected readonly pendingGameMasterSwap = signal<{ run: Run; player: RunSeat } | null>(null);
  protected readonly replacementGameMasterId = signal<number | null>(null);
  protected readonly incumbentGameMasters = computed(() => {
    const swap = this.pendingGameMasterSwap();
    return swap ? sortedTeamSeats(swap.run.seats.filter(seat => seat.role === 'GameMaster')) : [];
  });
  protected readonly selectedIncumbent = computed(() =>
    this.incumbentGameMasters().find(seat => seat.participantId === this.replacementGameMasterId()),
  );

  public promoteSeat(run: Run, seat: RunSeat): void {
    if (
      !this.canAssign() ||
      this.busy() ||
      this.assigning() ||
      run.isCancelled ||
      seat.role !== 'Player' ||
      !this.activity()?.gameMastersPerTeam
    )
      return;

    if (run.needsGameMasters) {
      this.saveGameMaster(run, seat);
      return;
    }
    const gameMasters = run.seats.filter(member => member.role === 'GameMaster');
    if (!gameMasters.length) return;
    this.replacementGameMasterId.set(gameMasters.length === 1 ? gameMasters[0].participantId : null);
    this.pendingGameMasterSwap.set({ run, player: seat });
  }

  protected dismissGameMasterSwap(): void {
    if (!this.busy()) this.pendingGameMasterSwap.set(null);
  }

  protected confirmGameMasterSwap(): void {
    const swap = this.pendingGameMasterSwap();
    const incumbent = this.selectedIncumbent();
    if (!swap || !incumbent || !this.canAssign() || this.busy() || this.assigning()) return;
    this.saveGameMaster(swap.run, swap.player, incumbent);
  }

  private saveGameMaster(run: Run, seat: RunSeat, incumbent?: RunSeat): void {
    this.busy.set(true);
    this.runApi
      .promote(run.id, seat.participantId, incumbent?.participantId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: updated => {
          this.pendingGameMasterSwap.set(null);
          this.schedules.update(schedules =>
            schedules.map(schedule =>
              schedule.id !== updated.scheduleId
                ? schedule
                : { ...schedule, runs: schedule.runs.map(team => (team.id === updated.id ? updated : team)) },
            ),
          );
          this.message.set({
            type: 'success',
            key: 'activities.detailFlow.assignment.' + (incumbent ? 'swappedGameMasters' : 'promoted'),
          });
          this.loadSchedules();
        },
        error: err => {
          this.pendingGameMasterSwap.set(null);
          const fallback = incumbent ? 'gameMasterSwapFailed' : 'promotionFailed';
          const key = activityErrorKey(err, fallback);
          this.show(
            'error',
            key === fallback ? 'activities.detailFlow.assignment.' + key : 'activities.messages.' + key,
          );
          if (incumbent && err.status === 409) this.loadSchedules();
        },
      });
  }

  public signupWishCount(scheduleId: number): number | null {
    if (!this.showPool(scheduleId)) return null;
    return this.signups().find(item => item.scheduleId === scheduleId)?.signups.length ?? null;
  }

  public assignedSeatCount(schedule: ActivitySchedule): number {
    return schedule.runs.reduce((count, run) => count + run.seats.length, 0);
  }

  protected readonly sortedTeamSeats = sortedTeamSeats;

  public seatRoleCount(run: Run, role: RunSeatRole): number {
    return run.seats.filter(seat => seat.role === role).length;
  }

  public assignmentBlocker(schedule: ActivitySchedule, row: SignupPoolRow): string | null {
    if (schedule.isCancelled && !this.groupId(schedule.id)) return 'scheduleCancelled';
    if (row.isLocked) return 'participantLocked';
    if (row.isBusy) return 'participantBusy';
    if (row.isOnTeam || schedule.runs.some(run => run.seats.some(seat => seat.participantId === row.participantId))) {
      return 'alreadyAssigned';
    }
    return this.eligibleGroupRuns(schedule, row).length ? null : 'noAvailableTeam';
  }

  public openAssignment(schedule: ActivitySchedule, row: SignupPoolRow): void {
    if (!this.canAssign() || this.busy() || this.assigning() || this.assignmentBlocker(schedule, row)) return;
    this.assignmentError.set(null);
    this.heroBlockers.set([]);
    this.assignment.set({ scheduleId: schedule.id, participantId: row.participantId, signupRole: row.role });
    const runs = this.assignmentRuns();
    this.assignmentRunId.set((runs.find(run => run.canUsePlayers) ?? runs[0])?.id ?? null);
  }

  protected selectAssignmentRun(runId: number | null): void {
    this.assignmentRunId.set(runId);
    this.assignmentError.set(null);
  }

  protected readonly selectedAssignmentRun = computed(() =>
    this.assignmentRuns().find(run => run.id === this.assignmentRunId()),
  );

  public canConfirmAssignment(role: RunSeatRole): boolean {
    const run = this.selectedAssignmentRun();
    return (
      !!run &&
      this.canAssign() &&
      !this.busy() &&
      !this.assigning() &&
      (role === 'Player' ? run.canUsePlayers : run.needsGameMasters)
    );
  }

  public dismissAssignment(): void {
    if (this.assigning()) return;
    this.assignment.set(null);
    this.assignmentRunId.set(null);
    this.assignmentError.set(null);
  }

  public confirmAssignment(role: RunSeatRole): void {
    const selected = this.assignment();
    const run = this.selectedAssignmentRun();
    if (!selected || !run || !this.canConfirmAssignment(role)) return;

    this.assigning.set(true);
    this.assignmentError.set(null);
    this.runApi
      .addSeat(run.id, {
        participantId: selected.participantId,
        role,
        signupRole: selected.signupRole,
        requireEligibleSignup: true,
      })
      .subscribe({
        next: () => {
          this.assigning.set(false);
          this.dismissAssignment();
          this.show('success', 'activities.detailFlow.assignment.assigned');
          this.loadSchedules();
        },
        error: (error: HttpErrorResponse) => {
          this.assigning.set(false);
          this.heroBlockers.set(heroConflictDetails(error));
          this.assignmentError.set(
            this.heroBlockers().length
              ? 'activities.messages.heroShiftOverlap'
              : error.status === 403
                ? 'activities.messages.' + activityErrorKey(error, 'editForbidden')
                : error.status === 409
                  ? 'activities.detailFlow.assignment.conflict'
                  : 'activities.detailFlow.assignment.failed',
          );
        },
      });
  }

  public groupId(scheduleId: number): number | null {
    return this.signups().find(item => item.scheduleId === scheduleId)?.juniorSignupGroupId ?? null;
  }

  public showPool(scheduleId: number): boolean {
    const group = this.groupId(scheduleId);
    return !group || this.signups().find(item => item.juniorSignupGroupId === group)?.scheduleId === scheduleId;
  }

  private groupSchedules(scheduleId: number): ActivitySchedule[] {
    const group = this.groupId(scheduleId);
    return this.schedules().filter(schedule =>
      group ? this.groupId(schedule.id) === group : schedule.id === scheduleId,
    );
  }

  private eligibleGroupRuns(schedule: ActivitySchedule, row: SignupPoolRow): Run[] {
    return this.groupSchedules(schedule.id).flatMap(candidate => {
      const actual = this.allRows(candidate.id).find(
        wish => wish.participantId === row.participantId && wish.role === row.role,
      );
      return actual ? this.eligibleRuns(candidate, actual) : [];
    });
  }

  public assignmentRunLabel(run: Run): string {
    return this.groupId(run.scheduleId) ? this.briefingClock(run.startTime) + ' · ' : '';
  }

  public readonly juniorDays = signal<JuniorSignupDay[]>([]);
  public readonly juniorDaysBusy = signal(false);

  public juniorTimeRange(schedule: ActivitySchedule): string {
    return `${formatClock(toConventionTime(schedule.startTime))}–${formatClock(toConventionTime(schedule.endTime))}`;
  }

  public juniorDayForSchedule(scheduleId: number): JuniorSignupDay | undefined {
    return this.juniorDays().find(
      day =>
        (day.scheduleIds.length > 1 || day.groupId) &&
        this.schedules().find(schedule => day.scheduleIds.includes(schedule.id))?.id === scheduleId,
    );
  }

  private loadJuniorDays(): void {
    if (this.activity()?.type !== 'Junior' || !this.canManage()) return;
    this.api
      .juniorSignupDays(this.activityId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: days => this.juniorDays.set(days),
        error: () => this.show('error', 'activities.juniorGroups.loadFailed'),
      });
  }

  public updateJuniorLimit(day: string, value: string | number): void {
    this.juniorDays.update(days =>
      days.map(row =>
        row.day === day
          ? { ...row, maxPlayerWishes: value === '' || value === null ? Number.NaN : Number(value) }
          : row,
      ),
    );
  }

  public juniorLimitValid(day: JuniorSignupDay): boolean {
    return (
      Number.isSafeInteger(day.maxPlayerWishes) &&
      day.maxPlayerWishes >= 0 &&
      (day.maxPlayerWishes === 0 || day.maxPlayerWishes >= day.playerWishes)
    );
  }

  public changeJuniorDay(day: JuniorSignupDay, remove = false): void {
    if (
      !this.canManage() ||
      this.juniorDaysBusy() ||
      (remove ? !day.canRemove : !day.canConfigure || !this.juniorLimitValid(day))
    )
      return;
    this.juniorDaysBusy.set(true);
    const operation = remove
      ? this.api.removeJuniorSignupDay(this.activityId, day.day)
      : this.api.saveJuniorSignupDay(this.activityId, day);
    operation.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.juniorDaysBusy.set(false);
        this.show('success', 'activities.juniorGroups.saved');
        this.loadSchedules();
      },
      error: () => {
        this.juniorDaysBusy.set(false);
        this.show('error', 'activities.juniorGroups.saveFailed');
        this.loadJuniorDays();
      },
    });
  }

  private eligibleRuns(schedule: ActivitySchedule, row: SignupPoolRow): Run[] {
    if (
      schedule.isCancelled ||
      row.isOnTeam ||
      row.isLocked ||
      row.isBusy ||
      schedule.runs.some(run => run.seats.some(seat => seat.participantId === row.participantId))
    ) {
      return [];
    }
    return schedule.runs.filter(run => !run.isCancelled && (run.canUsePlayers || run.needsGameMasters));
  }

  // --- Signups and dragging existing seats between runs ---

  // The rows the table shows (participants who are on a team are hidden)
  public poolRows(scheduleId: number): SignupPoolRow[] {
    const group = this.groupId(scheduleId);
    if (!this.showPool(scheduleId)) return [];
    return visibleRows(this.allRows(scheduleId)).map(row =>
      group
        ? {
            ...row,
            isBusy: this.groupSchedules(scheduleId).every(
              schedule =>
                this.allRows(schedule.id).find(
                  candidate => candidate.participantId === row.participantId && candidate.role === row.role,
                )?.isBusy !== false,
            ),
          }
        : row,
    );
  }

  public canDragSeat(scheduleId: number, participantId: number): boolean {
    return !this.groupId(scheduleId) && this.canAssign() && canDragSeat(this.allRows(scheduleId), participantId);
  }

  // Hovering a row shows the participant's languages, age, wanted activities and note (the previous system's info popup)
  public rowInfo(row: SignupPoolRow): string {
    const t = (key: string): string => this.translation.translate(key);
    const languages = row.activityLanguages.map(l => t(`participants.search.languages.${l}`)).join(', ');
    return [
      `${t('participants.fields.activityLanguages')}: ${languages}`,
      `${t('activities.signups.age')}: ${row.age ?? ''}`,
      `${t('participants.fields.desiredActivities')}: ${row.desiredActivities}`,
      `${t('participants.notes.commentNote')}: ${row.note ?? ''}`,
    ].join('\n');
  }

  public isFailed(scheduleId: number, participantId: number): boolean {
    return this.failed() === `${scheduleId}-${participantId}`;
  }

  // A participant moved to another run keeps the role of their seat (agreed 2026-11-14)
  public startSeatDrag(event: DragEvent, scheduleId: number, run: Run, seat: RunSeat): void {
    if (!this.canDragSeat(scheduleId, seat.participantId)) return;
    this.startDrag(event, { scheduleId, participantId: seat.participantId, role: seat.role, fromRunId: run.id });
  }

  // Only the runs of the dragged participant's schedule take a drop; the other schedules are greyed out
  public dragOverRun(event: DragEvent, scheduleId: number, run: Run): void {
    if (this.dragging()?.scheduleId !== scheduleId) return;
    event.preventDefault();
    if (event.dataTransfer) event.dataTransfer.dropEffect = 'move';
    this.hoveredRunId.set(run.id);
  }

  public dragLeaveRun(run: Run): void {
    if (this.hoveredRunId() === run.id) this.hoveredRunId.set(null);
  }

  public dropOnRun(event: DragEvent, scheduleId: number, run: Run): void {
    const item = this.dragging();
    if (item?.scheduleId !== scheduleId) return;
    event.preventDefault();
    this.dropHandled = true;
    this.applyDrop(item, seatChangeForDrop(item, run.id));
  }

  // The drag ended anywhere but on a run: a participant dragged off a run leaves it (the previous system removeFromGroups)
  public endDrag(): void {
    const item = this.dragging();
    if (item && !this.dropHandled) this.applyDrop(item, seatChangeForDrop(item, null));
    this.dragging.set(null);
    this.hoveredRunId.set(null);
    this.dropHandled = false;
  }

  private allRows(scheduleId: number): SignupPoolRow[] {
    return this.signups().find(s => s.scheduleId === scheduleId)?.signups ?? [];
  }

  private startDrag(event: DragEvent, item: DragItem): void {
    // Firefox only starts a drag with some data
    event.dataTransfer?.setData('text/plain', String(item.participantId));
    if (event.dataTransfer) event.dataTransfer.effectAllowed = 'move';
    this.dropHandled = false;
    this.dragging.set(item);
  }

  // The previous system groups/scheduleparticipant: off the old run, then onto the new one, with the runs' own checks. The page
  // is reloaded either way; a refused drop flashes the row red, as in the previous system.
  private applyDrop(item: DragItem, change: SeatChange | null): void {
    if (!change) return;
    const { participantId } = item;
    const add = change.add;
    const remove$ = this.runApi.removeSeat(change.removeFromRunId, participantId);
    const add$: Observable<unknown> =
      add === null
        ? of(null)
        : this.runApi.addSeat(add.runId, {
            participantId,
            role: add.role,
          } satisfies CreateRunSeatDto);
    this.busy.set(true);
    remove$.pipe(concatMap(() => add$)).subscribe({
      next: () => {
        this.loadSchedules();
      },
      error: () => {
        const key = `${item.scheduleId}-${participantId}`;
        this.failed.set(key);
        setTimeout(() => {
          if (this.failed() === key) this.failed.set(null);
        }, 700);
        this.loadSchedules();
      },
    });
  }

  private loadSchedules(): void {
    this.loadJuniorDays();
    this.busy.set(true);
    this.api.schedules(this.activityId).subscribe({
      next: schedules => {
        this.schedules.set(schedules);
        this.busy.set(false);
      },
      error: () => {
        this.schedules.set([]);
        this.show('error', 'activities.messages.scheduleLoadFailed');
      },
    });
    // The tables change with the runs (who is on a team)
    if (!this.mayReadRoster()) {
      this.signups.set([]);
      return;
    }
    this.api.signups(this.activityId).subscribe({
      next: signups => this.signups.set(signups),
      error: err => console.error('Failed to load signups:', err),
    });
  }

  private show(type: PageMessage['type'], key: string): void {
    this.busy.set(false);
    this.message.set({ type, key });
  }
}
