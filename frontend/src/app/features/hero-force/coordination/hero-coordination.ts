import { Input } from '../../../shared/components/input/input';
import { Checkbox } from '../../../shared/components/checkbox/checkbox';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router } from '@angular/router';
import { NzTableModule } from 'ng-zorro-antd/table';
import { TableControls, Button, Card, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { conventionLocalToIso, toConventionLocalInput } from '@shared/utils';
import { Observable } from 'rxjs';

export const HERO_COORDINATION = 'hero_force_management';
export const heroCoordinationGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(HERO_COORDINATION) || inject(Router).createUrlTree(['/hero-force']);

interface Category {
  id: number;
  nameDanish: string;
  nameEnglish: string;
}
interface Shift {
  id: number;
  title: string;
  startTime: string;
  endTime: string;
  maxParticipants: number;
  availabilityCategoryId: number | null;
  categoryName: string;
}
interface Volunteer {
  participantId: number;
  name: string;
}
interface Availability extends Volunteer {
  categoryId: number | null;
  date: string;
  period: string;
}
interface Assignment extends Volunteer {
  shiftId: number;
}
interface Overview {
  categories: Category[];
  shifts: Shift[];
  availability: Availability[];
  assignments: Assignment[];
}

const api = '/api/hero-force/coordination';

@Component({
  selector: 'app-hero-coordination',
  imports: [
    TableControls,
    Input,
    Checkbox,
    Select,
    SelectChoice,
    FormsModule,
    NzTableModule,
    Button,
    Card,
    TranslatePipe,
  ],
  templateUrl: './hero-coordination.html',
  styleUrl: './hero-coordination.scss',
})
export class HeroCoordinationComponent implements OnInit {
  private readonly http = inject(HttpClient);
  protected readonly i18n = inject(TranslationService);
  protected readonly data = signal<Overview | null>(null);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly selected = signal<number | null>(null);
  protected readonly vacanciesOnly = signal(false);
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
    (this.data()?.shifts ?? []).filter(shift => !this.vacanciesOnly() || this.remaining(shift) > 0),
  );
  protected readonly availability = computed(() =>
    (this.data()?.availability ?? []).filter(entry => !this.day() || entry.date === this.day()),
  );
  protected readonly volunteers = computed(() =>
    [...new Map((this.data()?.availability ?? []).map(entry => [entry.participantId, entry])).values()].sort((a, b) =>
      a.name.localeCompare(b.name, this.i18n.currentLang()),
    ),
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
  protected participantId: number | null = null;

  public ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.http.get<Overview>(api).subscribe({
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
      this.http.post<null>(api + '/categories', {
        nameDanish: this.nameDanish.trim(),
        nameEnglish: this.nameEnglish.trim() || null,
      }),
      () => {
        this.nameDanish = this.nameEnglish = '';
      },
    );
  }

  protected createShift(): void {
    const start = conventionLocalToIso(this.starts);
    const end = conventionLocalToIso(this.ends);
    if (!start || !end || this.categoryId === null || !this.title.trim()) return;
    if (end <= start) {
      this.error.set('invalidTime');
      return;
    }
    this.write(
      this.http.post<null>(api + '/shifts', {
        categoryId: this.categoryId,
        title: this.title.trim(),
        start,
        end,
        capacity: this.capacity,
      }),
      () => {
        this.title = '';
      },
    );
  }

  protected assign(): void {
    const shift = this.shift();
    if (!shift || this.participantId === null || this.participantId <= 0) return;
    this.write(
      this.http.put<null>(api + '/shifts/' + shift.id + '/assignments', { participantId: this.participantId }),
      () => {
        this.participantId = null;
      },
    );
  }

  protected unassign(shiftId: number, personId: number): void {
    this.write(this.http.delete<null>(api + '/shifts/' + shiftId + '/assignments/' + personId));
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
          code === 'full' || code === 'overlap' || code === 'categoryExists' || code === 'retry' ? code : 'writeFailed',
        );
      },
    });
  }
}
