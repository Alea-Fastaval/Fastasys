import { Input } from '../../../shared/components/input/input';
import { Checkbox } from '../../../shared/components/checkbox/checkbox';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router } from '@angular/router';
import { Table, Button, Card, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { conventionLocalToIso, toConventionLocalInput } from '@shared/utils';
import { Observable } from 'rxjs';

export const HERO_COORDINATION = 'hero_force_management';
export const heroCoordinationGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(HERO_COORDINATION) || inject(Router).createUrlTree(['/hero-force']);

import { Assignment, HeroForceApi, Overview, Shift, ShiftValues, Volunteer } from '../hero-force-api';
import { StaffingRequestsComponent } from './staffing-requests';

@Component({
  selector: 'app-hero-coordination',
  imports: [
    Table,
    Input,
    Checkbox,
    Select,
    SelectChoice,
    FormsModule,
    Button,
    Card,
    TranslatePipe,
    StaffingRequestsComponent,
  ],
  templateUrl: './hero-coordination.html',
  styleUrl: './hero-coordination.scss',
})
export class HeroCoordinationComponent implements OnInit {
  private readonly api = inject(HeroForceApi);
  protected readonly i18n = inject(TranslationService);
  protected readonly data = signal<Overview | null>(null);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  private readonly shiftForm = viewChild<ElementRef<HTMLFormElement>>('shiftForm');
  protected readonly editing = signal<Shift | null>(null);
  protected readonly selected = signal<number | null>(null);
  protected readonly candidates = signal<Volunteer[]>([]);
  protected readonly candidateSearch = signal('');
  protected readonly candidatesLoading = signal(false);
  protected readonly candidatesFailed = signal(false);
  protected readonly filteredCandidates = computed(() => {
    const query = this.candidateSearch().trim().toLocaleLowerCase();
    return this.candidates().filter(
      person => person.name.toLocaleLowerCase().includes(query) || String(person.participantId).includes(query),
    );
  });
  protected readonly vacanciesOnly = signal(false);
  protected readonly shiftArea = signal<number | null>(null);
  protected readonly shiftDay = signal('');
  protected readonly day = signal('');
  protected readonly categoryById = computed(() => new Map(this.data()?.categories.map(c => [c.id, c])));
  protected readonly assigned = computed(() => {
    const groups = new Map<number, Assignment[]>();
    for (const assignment of this.data()?.assignments ?? []) {
      const row = groups.get(assignment.shiftId) ?? [];
      row.push(assignment);
      groups.set(assignment.shiftId, row);
    }
    return groups;
  });
  protected readonly shifts = computed(() =>
    (this.data()?.shifts ?? []).filter(
      shift =>
        (!this.vacanciesOnly() || this.remaining(shift) > 0) &&
        (!this.shiftDay() || this.time(shift.startTime).slice(0, 10) === this.shiftDay()) &&
        (this.shiftArea() === null ||
          this.data()?.requests?.some(
            request => request.id === shift.staffingRequestId && request.organizerAreaId === this.shiftArea(),
          )),
    ),
  );
  protected readonly availability = computed(() =>
    (this.data()?.availability ?? []).filter(entry => !this.day() || entry.date === this.day()),
  );
  protected readonly shift = computed(() => this.data()?.shifts.find(row => row.id === this.selected()));
  protected readonly time = toConventionLocalInput;
  protected nameDanish = '';
  protected nameEnglish = '';
  protected title = '';
  protected categoryId: number | null = null;
  protected starts = '';
  protected ends = '';
  protected capacity = 1;
  protected meetingPlace = '';
  protected participantId: number | null = null;

  public ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.api.overview().subscribe({
      next: data => {
        this.data.set(data);
        this.loading.set(false);
      },
      error: () => {
        this.loading.set(false);
        this.failed.set(true);
      },
    });
  }

  protected remaining(shift: Shift): number {
    return Math.max(0, shift.maxParticipants - (this.assigned().get(shift.id)?.length ?? 0));
  }

  protected categoryName(id: number | null, fallback = ''): string {
    const category = id === null ? undefined : this.categoryById().get(id);
    return category
      ? this.i18n.currentLang() === 'en'
        ? category.nameEnglish || category.nameDanish
        : category.nameDanish
      : fallback || this.i18n.translate('heroCoordination.any');
  }

  protected createCategory(): void {
    if (!this.nameDanish.trim()) return;
    this.write(
      this.api.createCategory({
        nameDanish: this.nameDanish.trim(),
        nameEnglish: this.nameEnglish.trim() || null,
      }),
      () => {
        this.nameDanish = this.nameEnglish = '';
      },
    );
  }

  protected beginEdit(row: Shift): void {
    this.editing.set(row);
    this.title = row.title;
    this.categoryId = row.availabilityCategoryId;
    this.starts = this.time(row.startTime);
    this.ends = this.time(row.endTime);
    this.capacity = row.maxParticipants;
    this.meetingPlace = row.meetingPlace ?? '';
    this.error.set('');
    this.shiftForm()?.nativeElement.scrollIntoView?.({ block: 'start' });
  }

  protected cancelEdit(): void {
    this.editing.set(null);
    this.title = '';
    this.meetingPlace = '';
    this.categoryId = null;
    this.starts = this.ends = '';
    this.capacity = 1;
    this.error.set('');
  }

  protected saveShift(): void {
    const editing = this.editing();
    const start =
      editing && this.starts === this.time(editing.startTime) ? editing.startTime : conventionLocalToIso(this.starts);
    const end = editing && this.ends === this.time(editing.endTime) ? editing.endTime : conventionLocalToIso(this.ends);
    if (
      !start ||
      !end ||
      (this.categoryId === null && (!editing || editing.availabilityCategoryId !== null)) ||
      !this.title.trim()
    )
      return;
    if (Date.parse(end) <= Date.parse(start)) {
      this.error.set('invalidTime');
      return;
    }
    const values: ShiftValues = {
      categoryId: this.categoryId,
      title: this.title.trim(),
      start,
      end,
      capacity: this.capacity,
      ...(editing
        ? editing.usesTaskStart
          ? { meetingPlace: this.meetingPlace.trim() || null }
          : {}
        : { meetingPlace: this.meetingPlace.trim() || null }),
    };
    if (editing) {
      const expected: ShiftValues = {
        categoryId: editing.availabilityCategoryId,
        title: editing.title,
        start: editing.startTime,
        end: editing.endTime,
        capacity: editing.maxParticipants,
        ...(editing.usesTaskStart ? { meetingPlace: editing.meetingPlace || null } : {}),
      };
      this.write(this.api.updateShift(editing.id, expected, values), () => this.cancelEdit());
    } else {
      if (values.categoryId === null) return;
      this.write(this.api.createShift({ ...values, categoryId: values.categoryId }), () => {
        this.title = '';
      });
    }
  }

  protected selectShift(row: Shift): void {
    this.selected.set(row.id);
    this.participantId = null;
    this.candidateSearch.set('');
    this.candidates.set([]);
    this.candidatesFailed.set(false);
    this.candidatesLoading.set(false);
    this.candidatesLoading.set(true);
    this.api.candidates(row.id).subscribe({
      next: people => {
        if (this.selected() !== row.id) return;
        this.candidates.set(people);
        this.candidatesLoading.set(false);
      },
      error: () => {
        if (this.selected() !== row.id) return;
        this.candidatesLoading.set(false);
        this.candidatesFailed.set(true);
      },
    });
  }

  protected assign(): void {
    const shift = this.shift();
    if (!shift || this.participantId === null || this.participantId <= 0) return;
    this.write(this.api.assign(shift.id, this.participantId), () => {
      this.participantId = null;
    });
  }

  protected unassign(shiftId: number, personId: number): void {
    this.write(this.api.unassign(shiftId, personId));
  }

  private write(request: Observable<null>, onSuccess?: () => void): void {
    if (this.saving()) return;
    this.saving.set(true);
    this.error.set('');
    request.subscribe({
      next: () => {
        this.saving.set(false);
        onSuccess?.();
        this.load();
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        const payload: unknown = error.error;
        const code = payload && typeof payload === 'object' && 'code' in payload ? payload.code : undefined;
        this.error.set(
          code === 'full' ||
            code === 'overlap' ||
            code === 'categoryExists' ||
            code === 'retry' ||
            code === 'capacityBelowAssigned' ||
            code === 'editOverlap' ||
            code === 'notAttending'
            ? code
            : 'writeFailed',
        );
      },
    });
  }
}
