import { Component, OnInit, signal, inject, computed } from '@angular/core';
import { RunApi, heroConflictDetails } from '@features/activities/public-api';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { CreateRunSeatDto, RUN_SEAT_ROLES, Run, RunSeatRole } from '@shared/types';
import { Notifications, Icon, Card, Button, Input, Select, SelectChoice } from '@shared/components';
import { TimeSpanPipe, TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';
import { canManageActivity, canReadActivityRoster, TEAM_ASSIGNMENT_EDIT } from '@shared/types/module-privileges';

// The previous system hold/vis/:id:, plus adding and removing participants (the previous system groups/scheduleparticipant)
@Component({
  selector: 'app-run-detail',
  imports: [Icon, Select, SelectChoice, Button, Input, FormsModule, RouterLink, Card, TimeSpanPipe, TranslatePipe],
  templateUrl: './run-detail.html',
  styleUrl: './run-detail.scss',
})
export class RunDetailComponent implements OnInit {
  private readonly notifications = inject(Notifications);
  private readonly runApi = inject(RunApi);
  private readonly route = inject(ActivatedRoute);
  private readonly auth = inject(AuthService);
  protected readonly mayEdit = computed(() => canManageActivity(this.auth, this.run()?.activityType));
  protected readonly mayReadRoster = computed(() => canReadActivityRoster(this.auth));
  protected readonly mayPlaceTeams = computed(() => this.auth.hasPrivilege(...TEAM_ASSIGNMENT_EDIT));

  public readonly roles = RUN_SEAT_ROLES;
  public readonly run = signal<Run | null>(null);
  public readonly notFound = signal(false);
  public readonly busy = signal(false);
  public readonly heroBlockers = signal<string[]>([]);

  public participantId: number | null = null;
  public role: RunSeatRole | null = null;

  public ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    this.runApi.get(id).subscribe({
      next: data => this.run.set(data),
      error: () => this.notFound.set(true),
    });
  }

  // The previous system only offers the roles the team has room for (aktivitet/getholdneeds)
  public canAdd(run: Run, role: RunSeatRole): boolean {
    return !run.isCancelled && (role === 'Player' ? run.canUsePlayers : run.needsGameMasters);
  }

  public create(): void {
    const run = this.run();
    if (
      !this.mayPlaceTeams() ||
      this.auth.accessPreview() ||
      !run ||
      run.isCancelled ||
      this.participantId === null ||
      this.role === null
    )
      return;

    const dto: CreateRunSeatDto = { participantId: this.participantId, role: this.role };
    this.heroBlockers.set([]);
    this.busy.set(true);
    this.runApi.addSeat(run.id, dto).subscribe({
      next: updated => {
        this.run.set(updated);
        this.participantId = null;
        this.role = null;
        this.busy.set(false);
      },
      error: error => {
        this.heroBlockers.set(heroConflictDetails(error));
        if (this.heroBlockers().length) {
          this.busy.set(false);
        } else this.fail('participantAddFailed');
      },
    });
  }

  public delete(participantId: number): void {
    const run = this.run();
    if (!this.mayPlaceTeams() || this.auth.accessPreview() || !run) return;

    this.busy.set(true);
    this.runApi.removeSeat(run.id, participantId).subscribe({
      next: updated => {
        this.run.set(updated);
        this.busy.set(false);
      },
      error: () => this.fail('participantRemoveFailed'),
    });
  }

  private fail(key: string): void {
    this.busy.set(false);
    this.notifications.showTranslated('error', 'runs.messages.' + key);
  }
}
