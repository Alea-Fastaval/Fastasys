import { describe, it, expect } from 'vitest';
import { SignupPoolRow } from '@shared/types';
import { DragItem, canDragSeat, seatChangeForDrop, visibleRows } from './signup-pool';

const row = (overrides: Partial<SignupPoolRow>): SignupPoolRow => ({
  participantId: 1,
  name: 'Anna',
  role: 'Player',
  priority: 1,
  karma: 0,
  age: null,
  language: null,
  activityLanguages: [],
  desiredActivities: 0,
  desiredActivitiesReached: null,
  note: null,
  isOnTeam: false,
  isBusy: false,
  isLocked: false,
  isDoubleBooked: false,
  ...overrides,
});

describe('seatChangeForDrop', () => {
  const fromRun: DragItem = { scheduleId: 9, participantId: 1, role: 'Player', fromRunId: 20 };

  it('moves a participant from their run to another', () => {
    expect(seatChangeForDrop(fromRun, 21)).toEqual({ removeFromRunId: 20, add: { runId: 21, role: 'Player' } });
  });

  it('takes a participant dropped anywhere but on a run off their run', () => {
    expect(seatChangeForDrop(fromRun, null)).toEqual({ removeFromRunId: 20, add: null });
  });

  it('does nothing with a participant dropped on their own run', () => {
    expect(seatChangeForDrop(fromRun, 20)).toBeNull();
  });
});

describe('canDragSeat (dragging a participant off a run)', () => {
  it('needs a row of the participant in the table, like the previous system', () => {
    expect(canDragSeat([row({ role: 'GameMaster', priority: 0 }), row({ role: 'Player', priority: 2 })], 1)).toBe(true);
    expect(canDragSeat([row({ participantId: 2 })], 1)).toBe(false);
  });

  it("can't drag an activity-locked participant", () => {
    expect(canDragSeat([row({ isLocked: true })], 1)).toBe(false);
  });
});

describe('visibleRows', () => {
  it('hides the rows of participants on a team', () => {
    expect(
      visibleRows([row({ participantId: 1 }), row({ participantId: 2, isOnTeam: true })]).map(r => r.participantId),
    ).toEqual([1]);
  });
});
