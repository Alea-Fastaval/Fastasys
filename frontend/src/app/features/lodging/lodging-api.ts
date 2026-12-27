import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Assignment, CapacityConflict, LodgingSnapshot } from './sleep-planning/sleep-planning-model';

@Injectable({ providedIn: 'root' })
export class LodgingApi {
  private readonly http = inject(HttpClient);

  public planner() {
    return this.http.get<LodgingSnapshot>('/api/lodging');
  }

  public conflicts() {
    return this.http.get<CapacityConflict[]>('/api/lodging/conflicts');
  }

  public saveAssignments(changes: Assignment[]) {
    return this.http.put<LodgingSnapshot>('/api/lodging/assignments', { changes });
  }

  public defaults() {
    return this.http.post<LodgingSnapshot>('/api/lodging/defaults', {});
  }

  public link(participantIds: number[], allowMerge: boolean) {
    return this.http.post<LodgingSnapshot>('/api/lodging/groups', { participantIds, allowMerge });
  }

  public unlink(participantId: number) {
    return this.http.delete<LodgingSnapshot>(`/api/lodging/groups/members/${participantId}`);
  }
}
