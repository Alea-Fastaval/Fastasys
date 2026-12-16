import { RunSeatRole, SignupPoolRow } from '@shared/types';

// An existing seat dragged between the runs of a schedule.
export interface DragItem {
  scheduleId: number;
  participantId: number;
  // The role the participant gets on the run they are dropped on
  role: RunSeatRole;
  fromRunId: number;
}

// What a drop does to the participant's seats
export interface SeatChange {
  removeFromRunId: number;
  add: { runId: number; role: RunSeatRole } | null;
}

// A drop on another run moves the seat; a drop outside the runs removes it.
export function seatChangeForDrop(item: DragItem, targetRunId: number | null): SeatChange | null {
  if (targetRunId === item.fromRunId) return null;
  return {
    removeFromRunId: item.fromRunId,
    add: targetRunId === null ? null : { runId: targetRunId, role: item.role },
  };
}

// The previous system can only drag a participant off a run when they have a row in the schedule's table
// (FVActivity.locateParticipantForRow). An activity-locked participant can't be dragged. Moved to another run, they
// keep the role of their seat (agreed 2026-11-14; the previous system gave them the role of their last row in the table).
export function canDragSeat(rows: SignupPoolRow[], participantId: number): boolean {
  const own = rows.filter(row => row.participantId === participantId);
  return own.length > 0 && !own.some(row => row.isLocked);
}

// The previous system hides the rows of participants who are on a team (tr.on-team { display: none })
export function visibleRows(rows: SignupPoolRow[]): SignupPoolRow[] {
  return rows.filter(row => !row.isOnTeam);
}
