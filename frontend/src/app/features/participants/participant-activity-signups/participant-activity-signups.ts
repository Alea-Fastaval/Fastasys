import { Component, inject, signal, input, output } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import {
  ParticipantActivitySignup,
  ParticipantSignups,
  RunSeatRole,
  SignupActivityOption,
  SignupPrioritiesDto,
  SignupScheduleOption,
  SignupUpdateResult,
  UpdateSignupDto,
} from '@shared/types';
import { Icon, Card, Button, Input, Select, SelectChoice } from '@shared/components';
import { TimeSpanPipe, TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';

// The message (a key under participants.messages) for a refused signup request. The API gives a reason; the previous system's
// messages are kept where it had one.
export function signupErrorKey(err: HttpErrorResponse, fallback: string): string {
  switch ((err.error as { reason?: string } | null)?.reason) {
    case 'locked':
      return 'activitiesLocked';
    case 'alreadySignedUp':
      return 'signupAlreadySignedUp';
    case 'notSignedUp':
      return 'signupNotFound';
    case 'noGameMasters':
      return 'signupNoGameMasters';
    default:
      return fallback;
  }
}

// The row being changed in the box: the wish as it is, and the new schedule, priority and role
export interface SignupEditor {
  original: ParticipantActivitySignup;
  scheduleId: number;
  priority: number;
  role: RunSeatRole;
}

// The Aktivitetstilmeldinger box of the previous system participant page (visdeltager.phtml, .activity-signup): the
// participant's signup wishes with Aktivitet, Tid, Prio and S / SL. "Ret/slet" opens the edit page
// (deltager/updatetilmelding). Clicking a row lets the wish's schedule, priority and role be changed, or the wish be
// deleted (the previous system participant.js opens a dialog; here the row turns into the editor, like the page's other fields).
// When player wishes at the same time then share a priority, the box asks to sort them ("Sorter efter prioritet").
// Neither works for an activity-locked participant (fixed 2026-11-13: the previous system's dialog ignored the lock).
@Component({
  selector: 'app-participant-activity-signups',
  imports: [
    Icon,
    Input,
    Select,
    SelectChoice,
    Button,
    FormsModule,
    RouterLink,
    CdkDropList,
    CdkDrag,
    CdkDragHandle,
    Card,
    TimeSpanPipe,
    TranslatePipe,
  ],
  templateUrl: './participant-activity-signups.html',
  styleUrl: './participant-activity-signups.scss',
})
export class ParticipantActivitySignupsComponent {
  private readonly http = inject(HttpClient);
  private readonly translation = inject(TranslationService);

  public readonly signups = input.required<ParticipantActivitySignup[]>();
  public readonly participantId = input.required<number>();
  // The participant page allows changes unless the participant is activity-locked
  public readonly canEdit = input(false);

  // A wish was changed or deleted; the page reloads the participant (the previous system reloads the page).
  public readonly changed = output();

  public readonly options = signal<ParticipantSignups | null>(null);
  public readonly editor = signal<SignupEditor | null>(null);
  public readonly conflicts = signal<ParticipantActivitySignup[] | null>(null);
  public readonly errorKey = signal<string | null>(null);
  public readonly busy = signal(false);

  public startEdit(signup: ParticipantActivitySignup): void {
    if (!this.canEdit() || this.busy()) return;
    this.errorKey.set(null);
    const open = (): void => {
      this.editor.set({
        original: signup,
        scheduleId: signup.scheduleId,
        priority: signup.priority,
        role: signup.role,
      });
    };
    if (this.options()) {
      open();
      return;
    }
    this.http.get<ParticipantSignups>(`/api/participants/${this.participantId()}/signups`).subscribe({
      next: options => {
        this.options.set(options);
        open();
      },
      error: (err: HttpErrorResponse) => {
        this.errorKey.set(signupErrorKey(err, 'signupUpdateFailed'));
      },
    });
  }

  public isEditing(signup: ParticipantActivitySignup): boolean {
    const original = this.editor()?.original;
    return original?.scheduleId === signup.scheduleId && original.role === signup.role;
  }

  public activity(editor: SignupEditor): SignupActivityOption | undefined {
    return this.options()?.activities.find(a => a.id === editor.original.activityId);
  }

  // The wish's activity's schedules (the previous system aktiviteter/ajax/activity-schedules)
  public schedules(editor: SignupEditor): SignupScheduleOption[] {
    return this.activity(editor)?.schedules ?? [];
  }

  // An activity without game masters can't get a new game master wish (fixed 2026-11-13: the previous system dropped it silently)
  public gameMasterDisabled(editor: SignupEditor): boolean {
    return this.activity(editor)?.hasGameMasters === false && editor.original.role !== 'GameMaster';
  }

  public cancel(): void {
    this.editor.set(null);
  }

  // The previous system deltager/ajax/updateschedule
  public update(): void {
    const editor = this.editor();
    if (!editor) return;
    const { original } = editor;
    const dto: UpdateSignupDto = {
      scheduleId: editor.scheduleId,
      role: editor.role,
      priority: Number(editor.priority),
    };
    this.busy.set(true);
    this.http.put<SignupUpdateResult>(`${this.signupsUrl()}/${original.scheduleId}/${original.role}`, dto).subscribe({
      next: result => {
        this.busy.set(false);
        this.editor.set(null);
        if (result.status === 'conflict') {
          this.conflicts.set([...result.conflicts]);
        } else {
          this.changed.emit();
        }
      },
      error: (err: HttpErrorResponse) => {
        this.busy.set(false);
        this.errorKey.set(signupErrorKey(err, 'signupUpdateFailed'));
      },
    });
  }

  // The previous system deltager/ajax/removeschedule, after "Er du sikker?"
  public remove(): void {
    const editor = this.editor();
    if (!editor || !confirm(this.translation.translate('participants.signups.confirmDelete'))) return;
    const { original } = editor;
    this.busy.set(true);
    this.http.delete(`${this.signupsUrl()}/${original.scheduleId}/${original.role}`).subscribe({
      next: () => {
        this.busy.set(false);
        this.editor.set(null);
        this.changed.emit();
      },
      error: (err: HttpErrorResponse) => {
        this.busy.set(false);
        this.errorKey.set(signupErrorKey(err, 'signupDeleteFailed'));
      },
    });
  }

  public drop(event: CdkDragDrop<ParticipantActivitySignup[]>): void {
    const list = [...(this.conflicts() ?? [])];
    moveItemInArray(list, event.previousIndex, event.currentIndex);
    this.conflicts.set(list);
  }

  // "Sorter efter prioritet" (the previous system deltager/ajax/updateschedulepriorities): the order gives priorities 1, 2, 3, 4
  public savePriorities(): void {
    const list = this.conflicts();
    if (!list) return;
    const dto: SignupPrioritiesDto = { scheduleIds: list.map(signup => signup.scheduleId) };
    this.busy.set(true);
    this.http.put(`${this.signupsUrl()}/priorities`, dto).subscribe({
      next: () => {
        this.busy.set(false);
        this.conflicts.set(null);
        this.changed.emit();
      },
      error: (err: HttpErrorResponse) => {
        this.busy.set(false);
        this.errorKey.set(signupErrorKey(err, 'signupUpdateFailed'));
      },
    });
  }

  private signupsUrl(): string {
    return `/api/participants/${this.participantId()}/signups`;
  }
}
