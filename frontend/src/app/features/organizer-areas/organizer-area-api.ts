import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export interface Contact {
  userId: number | null;
  name: string | null;
}
export interface Assignment {
  hagContacts: Contact[];
  areaLeads: Contact[];
  organizers?: Contact[];
  notes: string | null;
}
export interface Area {
  nameDanish: string;
  nameEnglish: string | null;
  subcategory: string | null;
  areaEmail: string | null;
}
export interface AreaRow {
  area: Area & { id: number };
  assignment: Assignment | null;
  budgetStage: 'empty' | 'draft' | 'submitted' | 'approved';
  approvedRevision: number;
  canRemove: boolean;
}
export interface Person {
  id: number;
  name: string;
}

export interface Organizer {
  id: number;
  name: string;
  areaId: number | null;
  area: string | null;
  areaEnglish: string | null;
  title: string | null;
  reportsToId: number | null;
}

type AreaInput = Area & Omit<Assignment, 'organizers'> & { organizerUserIds: number[]; year: number | null };

@Injectable({ providedIn: 'root' })
export class OrganizerAreaApi {
  private readonly http = inject(HttpClient);
  private readonly endpoint = '/api/organizer-areas';

  public list() {
    return this.http.get<{ year: number; rows: AreaRow[] }>(this.endpoint);
  }

  public people() {
    return this.http.get<Person[]>(this.endpoint + '/people');
  }

  public save(id: number | null, input: AreaInput) {
    return id === null
      ? this.http.post<AreaRow['area']>(this.endpoint, input)
      : this.http.put<AreaRow['area']>(this.endpoint + '/' + id, input);
  }

  public remove(id: number, input: { confirmation: string; year: number | null }) {
    return this.http.post<null>(this.endpoint + '/' + id + '/remove', input);
  }

  public directory() {
    return this.http.get<Organizer[]>('/api/organizer-directory');
  }

  public updateDirectory(id: number, input: { title: string | null; reportsToId: number | null }) {
    return this.http.put<null>(`/api/organizer-directory/${id}`, input);
  }
}
