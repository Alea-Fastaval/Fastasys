import { ParticipantActivityApi } from '../participant-activity-api';
import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  ParticipantSeat,
  ParticipantSeats,
  RunSeatRole,
  SeatActivityOption,
  SeatRunOption,
  SeatScheduleOption,
  SeatWish,
  UpdateParticipantSeatsDto,
  UpdateParticipantSeatsResult,
} from '@shared/types';
import { Notifications, Card, Button, Select, SelectChoice } from '@shared/components';
import { TimeSpanPipe, TranslatePipe } from '@shared/pipes';
import { heroConflictDetails } from '../activity-errors';

// The API refuses an activity-locked participant with 409 and reason "locked" (409 alone can also mean that a seat
// was taken at the same time)
export function isLocked(err: HttpErrorResponse): boolean {
  return err.status === 409 && (err.error as { reason?: string } | null)?.reason === 'locked';
}

// The previous system ActivityController::ajaxGetHold disables a run that can use no more players and needs no more game masters
export function runOptionDisabled(run: SeatRunOption): boolean {
  return !run.canUsePlayers && !run.needsGameMasters;
}

// The previous system ActivityController::ajaxGetHoldNeeds disables Spiller when the run can use no more players and Spilleder
// when it needs no more game masters
export function roleOptionDisabled(run: SeatRunOption, role: RunSeatRole): boolean {
  return role === 'Player' ? !run.canUsePlayers : !run.needsGameMasters;
}

// The message "Opdater" goes back to the participant with. The previous system always said "Deltageren blev opdateret.", even when
// a run had no room or nothing changed (fixed 2026-11-21).
export function updateMessage(result: UpdateParticipantSeatsResult): { type: 'success' | 'error'; key: string } {
  if (result.fullRunIds.length > 0) {
    return { type: 'error', key: result.isChanged ? 'activitiesUpdatedRunFull' : 'activitiesNotUpdatedRunFull' };
  }
  return { type: 'success', key: result.isChanged ? 'updated' : 'activitiesNoChanges' };
}

// "Tilføj Aktivitet" (imwedit.js setupAktivitet): needs all four choices, and a run can only be in the list once
export function canAddSeat(
  seats: ParticipantSeat[],
  activity: SeatActivityOption | undefined,
  schedule: SeatScheduleOption | undefined,
  run: SeatRunOption | undefined,
  role: RunSeatRole | null,
): boolean {
  return !!activity && !!schedule && !!run && role !== null && !seats.some(seat => seat.runId === run.id);
}

// The previous system deltager/updateaktivitet/:id: ("Opdater Aktiviteter", the "Ret/slet" link of the Aktiviteter box). Pick an
// activity, a time, a run and a role, add it to the list, remove what should go, and "Opdater" saves the list.
// The list holds the participant's seats; the previous system also lists a designer's rows without a run, which can't be edited.
// Below "Opdater", the previous system lists the participant's signup wishes, each with a "Tilføj" button that adds a seat on a run
// of the wish's schedule with room for the role.
@Component({
  selector: 'app-participant-seats',
  imports: [Select, SelectChoice, Button, FormsModule, Card, TimeSpanPipe, TranslatePipe],
  templateUrl: './participant-seats.html',
  styleUrl: './participant-seats.scss',
})
export class ParticipantSeatsComponent implements OnInit {
  private readonly activityApi = inject(ParticipantActivityApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly notifications = inject(Notifications);

  public readonly participantId = Number(this.route.snapshot.paramMap.get('id'));
  public readonly page = signal<ParticipantSeats | null>(null);
  public readonly seats = signal<ParticipantSeat[]>([]);
  public readonly notFound = signal(false);
  public readonly busy = signal(false);
  public readonly heroBlockers = signal<string[]>([]);

  public activityId: number | null = null;
  public scheduleId: number | null = null;
  public runId: number | null = null;
  public role: RunSeatRole | null = null;

  public readonly roleOptionDisabled = roleOptionDisabled;
  public readonly runOptionDisabled = runOptionDisabled;

  public ngOnInit(): void {
    this.activityApi.seats(this.participantId).subscribe({
      next: page => {
        this.page.set(page);
        this.seats.set(page.seats);
      },
      error: (err: HttpErrorResponse) => {
        if (isLocked(err)) {
          // The previous system: "Deltagerens aktiviteter kan ikke ændres." on the participant page
          this.backToParticipant('error', 'activitiesLocked');
        } else {
          this.notFound.set(true);
        }
      },
    });
  }

  public activity(): SeatActivityOption | undefined {
    return this.page()?.activities.find(a => a.id === this.activityId);
  }

  public schedule(): SeatScheduleOption | undefined {
    return this.activity()?.schedules.find(s => s.id === this.scheduleId);
  }

  public run(): SeatRunOption | undefined {
    return this.schedule()?.runs.find(r => r.id === this.runId);
  }

  // Choosing again further up clears the choices below it, like the previous system's selects
  public activityChanged(): void {
    this.scheduleId = null;
    this.runId = null;
    this.role = null;
  }

  public scheduleChanged(): void {
    this.runId = null;
    this.role = null;
  }

  public runChanged(): void {
    this.role = null;
  }

  public canAdd(): boolean {
    return canAddSeat(this.seats(), this.activity(), this.schedule(), this.run(), this.role);
  }

  public add(): void {
    const activity = this.activity();
    const schedule = this.schedule();
    const run = this.run();
    const role = this.role;
    if (!activity || !schedule || !run || role === null || !this.canAdd()) return;

    this.seats.update(seats => [
      ...seats,
      {
        runId: run.id,
        runNumber: run.number,
        role,
        title: activity.title,
        titleEnglish: activity.titleEnglish,
        start: schedule.start,
        end: schedule.end,
      },
    ]);
  }

  // "Deltagerens tilmeldinger": a wish's "Tilføj" adds a seat on the run the API picked for it, once (fixed
  // 2026-11-13: the previous system's button needed Prototype.js and never worked)
  public canAddWish(wish: SeatWish): boolean {
    return wish.runId !== null && !this.seats().some(seat => seat.runId === wish.runId);
  }

  public addWish(wish: SeatWish): void {
    if (wish.runId === null || wish.runNumber === null || !this.canAddWish(wish)) return;
    const { runId, runNumber } = wish;
    this.seats.update(seats => [
      ...seats,
      {
        runId,
        runNumber,
        role: wish.role,
        title: wish.title,
        titleEnglish: wish.titleEnglish,
        start: wish.start,
        end: wish.end,
      },
    ]);
  }

  public remove(seat: ParticipantSeat): void {
    this.seats.update(seats => seats.filter(s => s !== seat));
  }

  // Goes back to the participant with what was done (see updateMessage) or an error
  public submit(): void {
    const dto: UpdateParticipantSeatsDto = {
      seats: this.seats().map(seat => ({ runId: seat.runId, role: seat.role })),
    };
    this.heroBlockers.set([]);
    this.busy.set(true);
    this.activityApi.updateSeats(this.participantId, dto).subscribe({
      next: result => {
        const { type, key } = updateMessage(result);
        this.backToParticipant(type, key);
      },
      error: (err: HttpErrorResponse) => {
        const blockers = heroConflictDetails(err);
        if (blockers.length) {
          this.heroBlockers.set(blockers);
          this.busy.set(false);
          return;
        }
        this.backToParticipant('error', isLocked(err) ? 'activitiesLocked' : 'activitiesUpdateFailed');
      },
    });
  }

  private backToParticipant(type: 'success' | 'error', key: string): void {
    this.notifications.showTranslated(type, 'participants.messages.' + key);
    void this.router.navigate(['/participants', this.participantId]);
  }
}
