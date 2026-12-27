import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { CheckInInputDto, CheckInResult, CheckInUndoResult, ParticipantCheckInDto } from '@shared/types';

@Injectable({ providedIn: 'root' })
export class CheckInApi {
  private readonly http = inject(HttpClient);

  public checkIn(dto: CheckInInputDto) {
    return this.http.post<CheckInResult>('/api/check-in', dto);
  }

  public undo(dto: CheckInInputDto) {
    return this.http.post<CheckInUndoResult>('/api/check-in/undo', dto);
  }

  public checkInParticipant(id: number, dto: ParticipantCheckInDto) {
    return this.http.post<CheckInResult>(`/api/participants/${id}/check-in`, dto);
  }
}
