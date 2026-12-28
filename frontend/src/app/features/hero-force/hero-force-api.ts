import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { HeroForceShift } from './hero-force.types';
import { ParticipantHeroAvailability, UpdateParticipantHeroAvailabilityDto } from './hero.types';

interface Category {
  id: number;
  nameDanish: string;
  nameEnglish: string;
}
export interface ShiftValues {
  categoryId: number | null;
  title: string;
  start: string;
  end: string;
  capacity: number;
  meetingPlace?: string | null;
}
export interface Shift {
  id: number;
  title: string;
  startTime: string;
  endTime: string;
  maxParticipants: number;
  availabilityCategoryId: number | null;
  categoryName: string;
  staffingRequestId?: number | null;
  usesTaskStart?: boolean;
  arrivalTime?: string | null;
  meetingPlace?: string;
}
export interface Volunteer {
  participantId: number;
  name: string;
}
interface Availability extends Volunteer {
  categoryId: number | null;
  date: string;
  period: string;
}
export interface Assignment extends Volunteer {
  shiftId: number;
}
export interface StaffingRequestInput {
  organizerAreaId: number;
  title: string;
  description: string;
  meetingPlace: string;
  start: string;
  end: string;
  requestedParticipants: number;
  revision: number;
}
export interface StaffingRequest extends StaffingRequestInput {
  id: number;
  arrival: string;
}
export interface StaffingArea {
  id: number;
  nameDanish: string;
  nameEnglish: string | null;
  isArchived: boolean;
}
export interface Overview {
  categories: Category[];
  shifts: Shift[];
  availability: Availability[];
  assignments: Assignment[];
  requests?: StaffingRequest[];
  areas?: StaffingArea[];
}

const api = '/api/hero-force/coordination';

@Injectable({ providedIn: 'root' })
export class HeroForceApi {
  private readonly http = inject(HttpClient);

  public shifts() {
    return this.http.get<HeroForceShift[]>('/api/hero-force/shifts');
  }

  public overview() {
    return this.http.get<Overview>(api);
  }

  public createCategory(input: { nameDanish: string; nameEnglish: string | null }) {
    return this.http.post<null>(api + '/categories', input);
  }

  public createShift(input: ShiftValues & { categoryId: number }) {
    return this.http.post<null>(api + '/shifts', input);
  }

  public updateShift(shiftId: number, expected: ShiftValues, shift: ShiftValues) {
    return this.http.put<null>(api + '/shifts/' + shiftId, { expected, shift });
  }

  public saveRequest(input: StaffingRequestInput, id?: number) {
    return id === undefined
      ? this.http.post<null>(api + '/requests', input)
      : this.http.put<null>(api + '/requests/' + id, input);
  }

  public deleteRequest(id: number, revision: number) {
    return this.http.delete<null>(api + '/requests/' + id, { params: { revision } });
  }

  public planRequest(id: number, input: { categoryId: number; capacity: number; revision: number }) {
    return this.http.post<null>(api + '/requests/' + id + '/shifts', input);
  }

  public candidates(shiftId: number) {
    return this.http.get<Volunteer[]>(api + '/shifts/' + shiftId + '/candidates');
  }

  public assign(shiftId: number, participantId: number) {
    return this.http.put<null>(api + '/shifts/' + shiftId + '/assignments', { participantId });
  }

  public unassign(shiftId: number, participantId: number) {
    return this.http.delete<null>(api + '/shifts/' + shiftId + '/assignments/' + participantId);
  }

  public availability(id: number) {
    return this.http.get<ParticipantHeroAvailability>(`/api/participants/${id}/hero-availability`);
  }

  public updateAvailability(id: number, input: UpdateParticipantHeroAvailabilityDto) {
    return this.http.put<null>(`/api/participants/${id}/hero-availability`, input);
  }
}
