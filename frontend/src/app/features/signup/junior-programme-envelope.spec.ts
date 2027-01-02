import { describe, expect, it } from 'vitest';
import { juniorProgrammeEnvelopes } from './signup-preview-form';

const window = (startsAt: string, endsAt: string) => ({ startsAt, endsAt });

describe('Junior programme envelopes for ordinary Plus activities', () => {
  it('holds arbitrary gaps on the same day but does not join separate days', () => {
    const saturdayMorning = window('2027-03-27T09:00:00Z', '2027-03-27T11:00:00Z');
    const saturdayEvening = window('2027-03-27T16:00:00Z', '2027-03-27T18:00:00Z');
    const sunday = window('2027-03-28T16:00:00Z', '2027-03-28T18:00:00Z');
    expect(juniorProgrammeEnvelopes([saturdayMorning, saturdayEvening, sunday], 4)).toEqual([
      { start: Date.parse(saturdayMorning.startsAt), end: Date.parse(saturdayEvening.endsAt) },
      { start: Date.parse(sunday.startsAt), end: Date.parse(sunday.endsAt) },
    ]);
  });

  it('includes a real window crossing the convention cutoff on both relevant days', () => {
    const overnight = window('2027-03-26T23:00:00Z', '2027-03-27T05:00:00Z');
    const saturday = window('2027-03-27T16:00:00Z', '2027-03-27T18:00:00Z');
    expect(juniorProgrammeEnvelopes([overnight, saturday], '4')).toEqual([
      { start: Date.parse(overnight.startsAt), end: Date.parse(overnight.endsAt) },
      { start: Date.parse(overnight.startsAt), end: Date.parse(saturday.endsAt) },
    ]);
  });

  it('does not extend a day with a single actual run or invalid windows', () => {
    const morning = window('2027-03-27T09:00:00Z', '2027-03-27T11:00:00Z');
    expect(juniorProgrammeEnvelopes([morning, window('invalid', 'invalid')], 4)).toEqual([
      { start: Date.parse(morning.startsAt), end: Date.parse(morning.endsAt) },
    ]);
  });
});
