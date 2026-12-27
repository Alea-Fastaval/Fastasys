import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import {
  CreateTicketTypeDto,
  ParticipantTickets,
  TicketCategory,
  TicketStatsGroup,
  TicketType,
  UpdateParticipantTicketsDto,
  UpdateTicketTypeDto,
} from '@shared/types';

type CategoryFields = Pick<TicketCategory, 'nameDa' | 'nameEn' | 'isArchived'>;

@Injectable({ providedIn: 'root' })
export class TicketApi {
  private readonly http = inject(HttpClient);
  private readonly typesUrl = '/api/ticket-types';
  private readonly categoriesUrl = '/api/ticket-categories';

  public listTypes() {
    return this.http.get<TicketType[]>(this.typesUrl);
  }
  public getType(id: string) {
    return this.http.get<TicketType>(`${this.typesUrl}/${id}`);
  }
  public createType(dto: CreateTicketTypeDto) {
    return this.http.post<TicketType>(this.typesUrl, dto);
  }
  public updateType(id: number, dto: UpdateTicketTypeDto) {
    return this.http.put<TicketType>(`${this.typesUrl}/${id}`, dto);
  }
  public deleteType(id: number) {
    return this.http.delete(`${this.typesUrl}/${id}`);
  }
  public statistics() {
    return this.http.get<TicketStatsGroup[]>(`${this.typesUrl}/stats`);
  }
  public listCategories() {
    return this.http.get<TicketCategory[]>(this.categoriesUrl);
  }
  public createCategory(fields: CategoryFields) {
    return this.http.post<TicketCategory>(this.categoriesUrl, fields);
  }
  public updateCategory(id: number, fields: CategoryFields) {
    return this.http.put<TicketCategory>(`${this.categoriesUrl}/${id}`, fields);
  }
  public deleteCategory(id: number) {
    return this.http.delete(`${this.categoriesUrl}/${id}`);
  }
  public archiveCategory(id: number) {
    return this.http.patch<TicketCategory>(`${this.categoriesUrl}/${id}/archive`, {});
  }
  public participantTickets(id: number) {
    return this.http.get<ParticipantTickets>(`/api/participants/${id}/tickets`);
  }
  public updateParticipantTickets(id: number, dto: UpdateParticipantTicketsDto) {
    return this.http.put(`/api/participants/${id}/tickets`, dto);
  }
}
