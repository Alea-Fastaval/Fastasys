import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';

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

function pinDate(date: string): Date {
  // A festival date is a calendar day in Denmark, not the viewer’s timezone.
  return new Date(date + 'T12:00:00Z');
}

export function calendarDate(entry: CalendarEntry, lang: string): string {
  const format = new Intl.DateTimeFormat(lang === 'da' ? 'da-DK' : 'en-GB', {
    day: 'numeric',
    month: 'long',
    timeZone: 'UTC',
  });
  const start = pinDate(entry.startDate);
  const end = entry.endDate && entry.endDate !== entry.startDate ? pinDate(entry.endDate) : null;
  return end ? format.formatRange(start, end) : format.format(start);
}

@Component({
  selector: 'app-annual-calendar',
  imports: [TranslatePipe],
  templateUrl: './annual-calendar.html',
  styleUrl: './annual-calendar.scss',
})
export class AnnualCalendarComponent implements OnInit {
  private readonly http = inject(HttpClient);
  protected readonly i18n = inject(TranslationService);
  protected readonly data = signal<(CalendarData<CalendarEntry> & { today: string }) | null>(null);
  protected readonly busy = signal(false);
  protected readonly failed = signal(false);
  protected readonly filters = calendarCategories;
  protected readonly filter = signal<CalendarCategory | 'all'>('all');
  protected readonly groups = computed(() => {
    const months = new Map<string, CalendarEntry[]>();
    for (const entry of this.data()?.entries ?? []) {
      if (this.filter() !== 'all' && entry.category !== this.filter()) continue;
      const key = entry.startDate.slice(0, 7);
      const group = months.get(key) ?? [];
      group.push(entry);
      months.set(key, group);
    }
    return [...months].map(([month, entries]) => ({ month, entries }));
  });
  protected readonly nextDeadline = computed(() => {
    const data = this.data();
    return data?.entries.find(row => row.category === 'deadline' && row.startDate >= data.today) ?? null;
  });

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.busy.set(true);
    this.failed.set(false);
    this.http.get<CalendarData<CalendarEntry> & { today: string }>('/api/public/annual-calendar').subscribe({
      next: data => {
        this.data.set(data);
        this.busy.set(false);
      },
      error: () => {
        this.failed.set(true);
        this.busy.set(false);
      },
    });
  }

  protected title(entry: CalendarEntry): string {
    return this.i18n.currentLang() === 'en' ? (entry.titleEn ?? entry.titleDa) : entry.titleDa;
  }

  protected description(entry: CalendarEntry): string | null {
    return this.i18n.currentLang() === 'en' ? (entry.descriptionEn ?? entry.descriptionDa) : entry.descriptionDa;
  }

  protected date(entry: CalendarEntry): string {
    return calendarDate(entry, this.i18n.currentLang());
  }

  protected monthName(month: string): string {
    return new Intl.DateTimeFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
      month: 'long',
      year: 'numeric',
      timeZone: 'UTC',
    }).format(pinDate(month + '-01'));
  }
}
