import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import {
  ParticipantSeats,
  ParticipantSignups,
  RunSeatRole,
  SignupPrioritiesDto,
  SignupUpdateResult,
  UpdateParticipantSeatsDto,
  UpdateParticipantSeatsResult,
  UpdateParticipantSignupsDto,
  UpdateSignupDto,
} from '@shared/types';

@Injectable({ providedIn: 'root' })
export class ParticipantActivityApi {
  private readonly http = inject(HttpClient);

  public seats(id: number) {
    return this.http.get<ParticipantSeats>(this.path(id) + '/seats');
  }
  public updateSeats(id: number, dto: UpdateParticipantSeatsDto) {
    return this.http.put<UpdateParticipantSeatsResult>(this.path(id) + '/seats', dto);
  }
  public signups(id: number) {
    return this.http.get<ParticipantSignups>(this.wishes(id));
  }
  public updateSignups(id: number, dto: UpdateParticipantSignupsDto) {
    return this.http.put<null>(this.wishes(id), dto);
  }
  public updateSignup(id: number, scheduleId: number, role: RunSeatRole, dto: UpdateSignupDto) {
    return this.http.put<SignupUpdateResult>(this.wishes(id) + '/' + scheduleId + '/' + role, dto);
  }
  public removeSignup(id: number, scheduleId: number, role: RunSeatRole) {
    return this.http.delete<null>(this.wishes(id) + '/' + scheduleId + '/' + role);
  }
  public updatePriorities(id: number, dto: SignupPrioritiesDto) {
    return this.http.put<null>(this.wishes(id) + '/priorities', dto);
  }
  private path(id: number) {
    return '/api/participants/' + id;
  }
  private wishes(id: number) {
    return this.path(id) + '/signups';
  }
}
