import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

export interface JuniorWaitlistEntry {
  participantId: number;
  name: string;
  submissionId: number | null;
  updatedAt: string;
  reserveTicketId: number;
  offerTotal: number | null;
  paid: number;
  unavailableReason: string | null;
}

export interface JuniorWaitlistOverview {
  occupied: number;
  places: number;
  waiting: number;
  reservePlaces: number;
  acceptedTicketId: number | null;
  unavailableReason: string | null;
  entries: JuniorWaitlistEntry[];
}

export interface JuniorOfferRequest {
  expectedSubmissionId: number;
  expectedUpdatedAt: string;
  expectedReserveTicketId: number;
  expectedAcceptedTicketId: number;
  expectedTotal: number;
  expectedPaid: number;
}

export interface JuniorPlaceOffer {
  participantId: number;
  submissionId: number;
  total: number;
  paid: number;
}

const url = '/api/management/junior-waitlist';

@Injectable({ providedIn: 'root' })
export class JuniorWaitlistApi {
  private readonly http = inject(HttpClient);

  public list() {
    return this.http.get<JuniorWaitlistOverview>(url);
  }

  public offer(participantId: number, reviewed: JuniorOfferRequest) {
    return this.http.post<JuniorPlaceOffer>(`${url}/${participantId}/offer`, reviewed);
  }
}
