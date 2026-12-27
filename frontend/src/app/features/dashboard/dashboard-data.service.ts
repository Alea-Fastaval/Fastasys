import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';

export interface OrderCount {
  id: number;
  name: string;
  nameEnglish: string | null;
  size: string | null;
  ordered: number;
  handedOut?: number | null;
}

export interface DashboardData {
  registrations: {
    total: number;
    last24Hours: number;
    last7Days: number;
    byDay: { date: string; count: number }[];
    byCategory: { id: number; name: string; count: number }[];
    ageReferenceDate: string;
    ageBands: number[];
    unknownAge: number;
    averageAge: number | null;
  };
  checkIns: { total: number; last24Hours: number; last72Hours: number; noShows: number | null };
  wear: OrderCount[];
  food: OrderCount[];
}

@Injectable({ providedIn: 'root' })
export class DashboardDataService {
  private readonly http = inject(HttpClient);

  public read(): Observable<DashboardData> {
    return this.http.get<DashboardData>('/api/dashboard', { cache: 'no-store' });
  }
}
