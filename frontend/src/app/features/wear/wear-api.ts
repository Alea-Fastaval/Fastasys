import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import {
  CreateWearAttributeDto,
  CreateWearImageDto,
  MoveWearTypeDto,
  ParticipantCategory,
  ParticipantWear,
  UpdateParticipantWearDto,
  UpdateWearAttributeDto,
  UpdateWearOrderReceivedDto,
  WearAttribute,
  WearBreakdown,
  WearHandoutDecisionDto,
  WearHandoutReview,
  WearImage,
  WearMiniList,
  WearOrderListParticipant,
  WearTypeDetail,
  WearTypeFieldsDto,
  WearTypeSummary,
} from '@shared/types';

@Injectable({ providedIn: 'root' })
export class WearApi {
  private readonly http = inject(HttpClient);

  public types() {
    return this.http.get<WearTypeSummary[]>('/api/wear-types');
  }
  public type(id: number | string | null) {
    return this.http.get<WearTypeDetail>(`/api/wear-types/${id}`);
  }
  public createType(dto: WearTypeFieldsDto) {
    return this.http.post<WearTypeDetail>('/api/wear-types', dto);
  }
  public updateType(id: number, dto: WearTypeFieldsDto) {
    return this.http.put<WearTypeDetail>(`/api/wear-types/${id}`, dto);
  }
  public deleteType(id: number) {
    return this.http.delete(`/api/wear-types/${id}`);
  }
  public moveType(id: number, dto: MoveWearTypeDto) {
    return this.http.put(`/api/wear-types/${id}/position`, dto);
  }
  public categories() {
    return this.http.get<ParticipantCategory[]>('/api/wear-types/categories');
  }
  public attributes() {
    return this.http.get<WearAttribute[]>('/api/wear-attributes');
  }
  public createAttribute(dto: CreateWearAttributeDto) {
    return this.http.post<WearAttribute>('/api/wear-attributes', dto);
  }
  public updateAttribute(id: number, dto: UpdateWearAttributeDto) {
    return this.http.put<WearAttribute>(`/api/wear-attributes/${id}`, dto);
  }
  public images() {
    return this.http.get<WearImage[]>('/api/wear-images');
  }
  public image(id: number) {
    return this.http.get(`/api/wear-images/${id}/file`, { responseType: 'blob' });
  }
  public uploadImage(dto: CreateWearImageDto) {
    return this.http.post<WearImage>('/api/wear-images', dto);
  }
  public breakdown() {
    return this.http.get<WearBreakdown>('/api/wear-orders/breakdown');
  }
  public orders(unfilled: boolean) {
    return this.http.get<WearOrderListParticipant[]>('/api/wear-orders', { params: { unfilled: String(unfilled) } });
  }
  public ordersByType(id: number, params: HttpParams) {
    return this.http.get<WearMiniList>(`/api/wear-orders/by-type/${id}`, { params });
  }
  public setReceived(id: number, dto: UpdateWearOrderReceivedDto) {
    return this.http.put(`/api/wear-orders/${id}/received`, dto);
  }
  public review(input: string) {
    return this.http.post<WearHandoutReview>('/api/wear-handout/review', { input });
  }
  public confirm(dto: WearHandoutDecisionDto, undo: boolean) {
    return this.http.post<WearHandoutReview>(
      undo ? '/api/wear-handout/confirm/undo' : '/api/wear-handout/confirm',
      dto,
    );
  }
  public participantOrders(id: number) {
    return this.http.get<ParticipantWear>(`/api/participants/${id}/wear`);
  }
  public updateParticipantOrders(id: number, dto: UpdateParticipantWearDto) {
    return this.http.put(`/api/participants/${id}/wear`, dto);
  }
}
