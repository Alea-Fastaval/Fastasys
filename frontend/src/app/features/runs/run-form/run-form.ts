import { Component, OnInit, computed, signal, inject } from '@angular/core';
import { TEAM_ASSIGNMENT_EDIT } from '@shared/types/module-privileges';
import { HttpClient } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Run, RunRoom, UpdateRunDto } from '@shared/types';
import { Notifications, Card, Button, Select } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { bookingRoomOptions, shownRoom } from '../../resources/rooms/booking-room-options';

// The previous system shows a room as trim("beskrivelse, omraade, skole", ' ,'); Fastasys rooms have a name and a location
export function roomLabel(room: Pick<RunRoom, 'name' | 'location'>): string {
  return `${room.name}, ${room.location}`.replace(/^[ ,]+|[ ,]+$/g, '');
}

// The previous system hold/edit/:id: (only the room can be changed) and its delete confirmation
@Component({
  selector: 'app-run-form',
  imports: [Select, Button, FormsModule, Card, TranslatePipe],
  templateUrl: './run-form.html',
  styleUrl: './run-form.scss',
})
export class RunFormComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly notifications = inject(Notifications);

  public readonly run = signal<Run | null>(null);
  public readonly rooms = signal<RunRoom[]>([]);
  private readonly translation = inject(TranslationService);
  protected readonly shownRoom = shownRoom;
  protected readonly roomChoices = computed(() => {
    this.translation.translations();
    return bookingRoomOptions(this.rooms(), key => this.translation.translate(key));
  });
  public readonly notFound = signal(false);
  public readonly busy = signal(false);
  public readonly confirmingDelete = signal(false);
  private readonly auth = inject(AuthService);
  protected readonly mayDelete = computed(
    () => this.auth.hasPrivilege(...TEAM_ASSIGNMENT_EDIT) && !this.auth.accessPreview(),
  );

  public roomId: number | null = null;

  public ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    this.http.get<Run>(`/api/runs/${id}`).subscribe({
      next: run => {
        this.run.set(run);
        this.roomId = run.roomId;
      },
      error: () => this.notFound.set(true),
    });
    this.http.get<RunRoom[]>(`/api/runs/${id}/available-rooms`).subscribe({
      next: rooms => this.rooms.set(rooms),
      error: err => console.error('Failed to load rooms:', err),
    });
  }

  // The previous system redirects to the run with a success or error message either way
  public submit(): void {
    const run = this.run();
    if (!run || this.roomId === null) return;

    const dto: UpdateRunDto = { roomId: this.roomId };
    this.busy.set(true);
    this.http.put<Run>(`/api/runs/${run.id}`, dto).subscribe({
      next: () => {
        this.notifications.showTranslated('success', 'runs.messages.updated');
        this.router.navigate(['/runs', run.id]);
      },
      error: () => {
        this.notifications.showTranslated('error', 'runs.messages.updateFailed');
        this.router.navigate(['/runs', run.id]);
      },
    });
  }

  // The previous system "Fortryd" goes to the hold overview page, without a message
  public cancel(): void {
    this.router.navigate(['/runs']);
  }

  public askDelete(): void {
    if (this.mayDelete()) this.confirmingDelete.set(true);
  }

  // The previous system delete confirmation always removes the participants' seats together with the run
  public confirmDelete(): void {
    const run = this.run();
    if (!run || !this.mayDelete()) return;

    this.busy.set(true);
    this.http.delete(`/api/runs/${run.id}`, { params: { removeParticipants: true } }).subscribe({
      next: () => {
        this.notifications.showTranslated('success', 'runs.messages.deleted');
        this.router.navigate(['/runs']);
      },
      error: () => {
        this.notifications.showTranslated('error', 'runs.messages.deleteFailed');
        this.router.navigate(['/runs']);
      },
    });
  }

  // The previous system "Fortryd" on the delete confirmation goes to the list of all runs, without a message
  public cancelDelete(): void {
    this.router.navigate(['/runs']);
  }
}
