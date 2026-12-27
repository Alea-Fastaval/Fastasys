import { CalendarEntry } from './annual-calendar-api';

export function pinDate(date: string): Date {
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
