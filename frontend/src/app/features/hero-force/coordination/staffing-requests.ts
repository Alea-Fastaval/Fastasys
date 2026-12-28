import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Button, Card, Checkbox, Input, Select, SelectChoice, Table } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { conventionLocalToIso, toConventionLocalInput } from '@shared/utils';
import { Observable } from 'rxjs';
import { HeroForceApi, Overview, StaffingRequest, StaffingRequestInput } from '../hero-force-api';

@Component({
  selector: 'app-staffing-requests',
  imports: [Button, Card, Checkbox, Input, Select, SelectChoice, Table, FormsModule, TranslatePipe],
  templateUrl: './staffing-requests.html',
  styleUrl: './hero-coordination.scss',
})
export class StaffingRequestsComponent {
  private readonly api = inject(HeroForceApi);
  protected readonly i18n = inject(TranslationService);
  public readonly overview = input.required<Overview>();
  public readonly changed = output();
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly editing = signal<StaffingRequest | null>(null);
  protected readonly planning = signal<StaffingRequest | null>(null);
  protected readonly areaFilter = signal<number | null>(null);
  protected readonly dayFilter = signal('');
  protected readonly missingOnly = signal(false);
  protected readonly time = toConventionLocalInput;
  protected readonly rows = computed(() => {
    const overview = this.overview();
    return (overview.requests ?? [])
      .map(request => {
        const shifts = overview.shifts.filter(shift => shift.staffingRequestId === request.id);
        const planned = shifts.reduce((sum, shift) => sum + shift.maxParticipants, 0);
        const assigned = overview.assignments.filter(assignment =>
          shifts.some(shift => shift.id === assignment.shiftId),
        ).length;
        return { request, planned, assigned, vacant: Math.max(0, planned - assigned) };
      })
      .filter(
        row =>
          (!this.areaFilter() || row.request.organizerAreaId === this.areaFilter()) &&
          (!this.dayFilter() || this.time(row.request.start).slice(0, 10) === this.dayFilter()) &&
          (!this.missingOnly() || row.vacant > 0 || row.planned < row.request.requestedParticipants),
      );
  });
  protected areaId: number | null = null;
  protected title = '';
  protected description = '';
  protected place = '';
  protected start = '';
  protected end = '';
  protected count = 1;
  protected categoryId: number | null = null;
  protected capacity = 1;

  protected areaName(id: number): string {
    const area = this.overview().areas?.find(row => row.id === id);
    return area ? (this.i18n.currentLang() === 'en' ? area.nameEnglish || area.nameDanish : area.nameDanish) : '#' + id;
  }

  protected edit(request: StaffingRequest): void {
    this.editing.set(request);
    this.areaId = request.organizerAreaId;
    this.title = request.title;
    this.description = request.description;
    this.place = request.meetingPlace;
    this.start = this.time(request.start);
    this.end = this.time(request.end);
    this.count = request.requestedParticipants;
    this.error.set('');
  }

  protected clear(): void {
    this.editing.set(null);
    this.areaId = null;
    this.title = this.description = this.place = this.start = this.end = '';
    this.count = 1;
    this.error.set('');
  }

  protected save(): void {
    const existing = this.editing();
    const start =
      existing && this.start === this.time(existing.start) ? existing.start : conventionLocalToIso(this.start);
    const end = existing && this.end === this.time(existing.end) ? existing.end : conventionLocalToIso(this.end);
    if (!start || !end || this.areaId === null || !this.title.trim() || !this.description.trim() || !this.place.trim())
      return;
    if (Date.parse(end) <= Date.parse(start) || Date.parse(end) - Date.parse(start) > 3 * 60 * 60_000) {
      this.error.set('invalidRequest');
      return;
    }
    const input: StaffingRequestInput = {
      organizerAreaId: this.areaId,
      title: this.title.trim(),
      description: this.description.trim(),
      meetingPlace: this.place.trim(),
      start,
      end,
      requestedParticipants: this.count,
      revision: existing?.revision ?? 0,
    };
    this.write(this.api.saveRequest(input, existing?.id), () => this.clear());
  }

  protected plan(request: StaffingRequest): void {
    this.planning.set(request);
    this.capacity = request.requestedParticipants;
    this.categoryId = null;
    this.error.set('');
  }

  protected savePlan(): void {
    const request = this.planning();
    if (!request || this.categoryId === null) return;
    this.write(
      this.api.planRequest(request.id, {
        categoryId: this.categoryId,
        capacity: this.capacity,
        revision: request.revision,
      }),
      () => this.planning.set(null),
    );
  }

  protected remove(request: StaffingRequest): void {
    if (confirm(this.i18n.translate('heroCoordination.confirmDeleteRequest')))
      this.write(this.api.deleteRequest(request.id, request.revision));
  }

  private write(request: Observable<null>, success?: () => void): void {
    if (this.saving()) return;
    this.saving.set(true);
    this.error.set('');
    request.subscribe({
      next: () => {
        this.saving.set(false);
        success?.();
        this.changed.emit();
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        const payload: unknown = error.error;
        const code = payload && typeof payload === 'object' && 'code' in payload ? payload.code : undefined;
        this.error.set(
          code === 'invalidRequest' || code === 'requestPlanned' || code === 'retry' ? code : 'writeFailed',
        );
      },
    });
  }
}
