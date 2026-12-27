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
}
export interface Shift {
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
export interface Assignment extends Volunteer {
  shiftId: number;
}
export interface Overview {
  categories: Category[];
  shifts: Shift[];
  availability: Availability[];
  assignments: Assignment[];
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
