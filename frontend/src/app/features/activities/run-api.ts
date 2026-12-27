import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import {
  BookingRoomOption,
  CreateRunDto,
  CreateRunSeatDto,
  Run,
  RunRoom,
  RunSummary,
  UpdateRunDto,
} from '@shared/types';

@Injectable({ providedIn: 'root' })
export class RunApi {
  private readonly http = inject(HttpClient);
  private readonly endpoint = '/api/runs';

  public list() {
    return this.http.get<RunSummary[]>(this.endpoint);
  }
  public get(id: number | string | null) {
    return this.http.get<Run>(this.path(id));
  }
  public rooms(id: number | string | null) {
    return this.http.get<RunRoom[]>(this.path(id) + '/available-rooms');
  }
  public scheduleRooms(id: number) {
    return this.http.get<BookingRoomOption[]>(this.endpoint + '/schedule/' + id + '/available-rooms');
  }
  public create(dto: CreateRunDto) {
    return this.http.post<Run>(this.endpoint, dto);
  }
  public update(id: number, dto: UpdateRunDto) {
    return this.http.put<Run>(this.path(id), dto);
  }
  public remove(id: number, removeParticipants: boolean) {
    return this.http.delete<null>(this.path(id), { params: { removeParticipants } });
  }
  public addSeat(id: number, dto: CreateRunSeatDto) {
    return this.http.post<Run>(this.path(id) + '/seats', dto);
  }
  public removeSeat(id: number, participantId: number) {
    return this.http.delete<Run>(this.path(id) + '/seats/' + participantId);
  }
  public promote(id: number, participantId: number, replaceGameMasterId?: number) {
    return this.http.put<Run>(this.path(id) + '/seats/' + participantId + '/game-master', null, {
      params: replaceGameMasterId === undefined ? {} : { replaceGameMasterId },
    });
  }
  private path(id: number | string | null) {
    return this.endpoint + '/' + id;
  }
}
