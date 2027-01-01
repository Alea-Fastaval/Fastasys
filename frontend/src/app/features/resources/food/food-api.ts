import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { FoodDiet, FoodType, MealPeriod, ParticipantFood, UpdateParticipantFoodDto } from '@shared/types';
import { firstValueFrom } from 'rxjs';

export const mealPeriods: readonly MealPeriod[] = ['Breakfast', 'Lunch', 'Dinner'];
export const foodDiets: readonly FoodDiet[] = ['Standard', 'Vegetarian', 'Vegan'];

export interface FoodTypeFields {
  name: string;
  nameEnglish: string;
  descriptionDanish: string;
  descriptionEnglish: string;
  isOfferedInSignup: boolean;
  price: number | null;
  mealPeriod: MealPeriod | null;
  diet: FoodDiet | null;
  servingId: number | null;
}

export interface ServingFields {
  date: string;
  mealPeriod: MealPeriod;
  startsAt: string;
  endsAt: string;
}

export interface FoodServing extends ServingFields {
  id: number;
  isCurrent: boolean;
  foodTypeIds: number[];
}

export interface FoodCount {
  foodTypeId: number;
  ordered: number;
  handedOut: number;
}

export interface FoodOrder extends FoodCount {
  offered: number;
  remaining: number;
}

export interface FoodParticipant {
  id: number;
  name: string;
  orders: FoodOrder[];
}

export interface FoodPortion {
  requestId: string;
  participantId: number;
  foodTypeId: number;
}

export interface FoodOffer {
  id: string;
  participantId: number;
  participantName: string;
  foodTypeId: number;
}

export function foodError(error: unknown): string {
  const code = error instanceof HttpErrorResponse ? error.error?.code : undefined;
  return 'foodManagement.errors.' + (typeof code === 'string' ? code : 'requestFailed');
}

@Injectable({ providedIn: 'root' })
export class FoodApi {
  private readonly http = inject(HttpClient);
  private readonly root = '/api/food';

  public types() {
    return firstValueFrom(this.http.get<FoodType[]>(this.root + '/types'));
  }

  public saveType(fields: FoodTypeFields, id: number | null) {
    const { servingId, ...details } = fields;
    const request = { ...details, servingIds: servingId === null ? [] : [servingId] };
    return firstValueFrom(
      id === null
        ? this.http.post<FoodType>(this.root + '/types', request)
        : this.http.put<FoodType>(this.root + '/types/' + id, request),
    );
  }

  public servings() {
    return firstValueFrom(this.http.get<FoodServing[]>(this.root + '/servings'));
  }

  public deleteType(id: number) {
    return firstValueFrom(this.http.delete<null>(this.root + '/types/' + id));
  }

  public createServing(fields: ServingFields) {
    return firstValueFrom(
      this.http.post<FoodServing>(this.root + '/servings', {
        ...fields,
        startsAt: fields.startsAt + ':00',
        endsAt: fields.endsAt + ':00',
      }),
    );
  }

  public updateServing(id: number, startsAt: string, endsAt: string) {
    return firstValueFrom(
      this.http.put<FoodServing>(this.servingUrl(id), { startsAt: startsAt + ':00', endsAt: endsAt + ':00' }),
    );
  }

  public deleteServing(id: number) {
    return firstValueFrom(this.http.delete<null>(this.servingUrl(id)));
  }

  public counts() {
    return firstValueFrom(this.http.get<(FoodCount & { date: string })[]>(this.root + '/servings/counts'));
  }

  public setOrder(serving: number, participantId: number, foodTypeId: number, quantity: number) {
    return firstValueFrom(
      this.http.put<null>(this.servingUrl(serving) + '/order', { participantId, foodTypeId, quantity }),
    );
  }

  public participant(serving: number, lookup: string) {
    return firstValueFrom(
      this.http.get<FoodParticipant>(this.servingUrl(serving) + '/participants/' + encodeURIComponent(lookup)),
    );
  }

  public handOut(serving: number, portion: FoodPortion) {
    return firstValueFrom(this.http.post<{ id: string }>(this.servingUrl(serving) + '/handouts', portion));
  }

  public undo(serving: number, id: string) {
    return firstValueFrom(this.http.put<null>(this.servingUrl(serving) + '/handouts/' + id + '/undo', null));
  }

  public offers(serving: number) {
    return firstValueFrom(this.http.get<FoodOffer[]>(this.servingUrl(serving) + '/offers'));
  }

  public offer(serving: number, portion: FoodPortion) {
    return firstValueFrom(this.http.post<null>(this.servingUrl(serving) + '/offers', portion));
  }

  public transfer(serving: number, offerId: string, buyerId: number) {
    return firstValueFrom(
      this.http.put<null>(this.servingUrl(serving) + '/offers/' + offerId + '/transfer', { buyerId }),
    );
  }

  public cancelOffer(serving: number, offerId: string) {
    return firstValueFrom(this.http.delete<null>(this.servingUrl(serving) + '/offers/' + offerId));
  }

  public participantOrders(participantId: number) {
    return this.http.get<ParticipantFood>(`/api/participants/${participantId}/food`);
  }

  public updateParticipantOrders(participantId: number, dto: UpdateParticipantFoodDto) {
    return this.http.put(`/api/participants/${participantId}/food`, dto);
  }

  private servingUrl(id: number): string {
    return this.root + '/servings/' + id;
  }
}
