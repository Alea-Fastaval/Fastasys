import { ParticipantHeroSignup } from '@shared/types';
import { Weekday, toConventionTime } from '@shared/utils';

// The day of a date (yyyy-MM-dd, a day in Denmark). Noon UTC is the same day in Copenhagen all year.
export function weekdayOf(date: string): Weekday {
  return toConventionTime(`${date}T12:00:00Z`).weekday;
}

// The period the previous system shows for a signup: the day's name and the hours, e.g. "Onsdag 7-12"
// (DeltagereGDSTilmeldinger::getMeaningfulPeriod: date('l ' . hours) with danishDayNames)
export function heroSignupPeriodText(
  signup: Pick<ParticipantHeroSignup, 'date' | 'hours'>,
  dayName: (weekday: Weekday) => string,
): string {
  return `${dayName(weekdayOf(signup.date))} ${signup.hours}`;
}
