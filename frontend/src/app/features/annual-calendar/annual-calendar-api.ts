import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export const calendarCategories = ['deadline', 'signup', 'festival', 'planning'] as const;
export type CalendarCategory = (typeof calendarCategories)[number];
export interface CalendarEntry {
  id: number;
  titleDa: string;
  titleEn: string | null;
  descriptionDa: string | null;
  descriptionEn: string | null;
  category: CalendarCategory;
  startDate: string;
  endDate: string | null;
  startTime: string | null;
}
export interface CalendarData<T extends CalendarEntry> {
  year: number | null;
  entries: T[];
}

export interface AdminEntry extends CalendarEntry {
  isPublic: boolean;
  stamp: string;
}

type CalendarInput = Omit<AdminEntry, 'stamp'> & { year: number; stamp: string | null };

@Injectable({ providedIn: 'root' })
export class AnnualCalendarApi {
  private readonly http = inject(HttpClient);
  private readonly endpoint = '/api/annual-calendar';

  public published() {
    return this.http.get<CalendarData<CalendarEntry> & { today: string }>('/api/public/annual-calendar');
  }

  public entries() {
    return this.http.get<CalendarData<AdminEntry>>(this.endpoint);
  }

  public save(id: number, input: CalendarInput) {
    return id
      ? this.http.put<AdminEntry>(this.endpoint + '/' + id, input)
      : this.http.post<AdminEntry>(this.endpoint, input);
  }

  public remove(id: number, stamp: string) {
    return this.http.delete<null>(this.endpoint + '/' + id, { params: { stamp } });
  }
}
