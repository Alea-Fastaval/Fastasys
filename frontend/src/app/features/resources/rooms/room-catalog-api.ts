import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { BookingRoomOption, Room as CatalogRoom } from '@shared/types';
import type { RoomAttributeValue } from './room-attributes';

export type RoomCatalogEntry = CatalogRoom & {
  readonly attributes?: readonly RoomAttributeValue[];
  readonly allowsSleeping?: boolean;
  readonly sleepingCapacity?: number | null;
  readonly isBookable?: boolean;
  readonly photoCount?: number;
  readonly lodgingRoomType?: string | null;
  readonly isDefaultLodgingRoom?: boolean;
};

export interface RoomCapacityConflict {
  readonly date: string;
  readonly assigned: number;
  readonly capacity: number;
  readonly over: number;
}

interface RoomFields {
  readonly name: string;
  readonly location: string;
  readonly capacity: number | null;
  readonly allowsSleeping: boolean;
  readonly sleepingCapacity: number | null;
  readonly lodgingRoomType: string;
  readonly isDefaultLodgingRoom: boolean;
  readonly isBookable: boolean;
  readonly description: string;
  readonly attributes?: readonly RoomAttributeValue[];
  readonly lodgingImpactToken?: string;
}

@Injectable({ providedIn: 'root' })
export class RoomCatalogApi {
  private readonly http = inject(HttpClient);

  public list() {
    return this.http.get<RoomCatalogEntry[]>('/api/rooms');
  }

  public bookingOptions() {
    return this.http.get<BookingRoomOption[]>('/api/rooms/booking-options');
  }

  public previewCapacity(id: number, sleepingCapacity: number) {
    return this.http.get<readonly RoomCapacityConflict[]>(`/api/rooms/${id}/lodging-impact`, {
      params: { sleepingCapacity },
      observe: 'response',
    });
  }

  public save(id: number | null, fields: RoomFields) {
    return id === null
      ? this.http.post<RoomCatalogEntry>('/api/rooms', fields)
      : this.http.put<RoomCatalogEntry>(`/api/rooms/${id}`, fields);
  }

  public delete(id: number) {
    return this.http.delete(`/api/rooms/${id}`);
  }
}
