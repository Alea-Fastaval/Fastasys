import { describe, expect, it } from 'vitest';
import { setScheduleVisibility } from './schedule-visibility';

describe('explicit signup-only occurrence intent', () => {
  it('leaves a nonpublisher draft room untouched until explicitly selected', () => {
    const draft = { roomId: 7, showInSignup: true, showInProgramme: false, signupOnly: false };
    setScheduleVisibility(draft, 'signup', true);
    expect(draft.roomId).toBe(7);
    expect(draft.signupOnly).toBe(false);
    setScheduleVisibility(draft, 'signupOnly', true);
    expect(draft.signupOnly).toBe(true);
    expect(draft.roomId).toBeNull();
  });

  it('withdraws the programme intentionally and never retains a meeting point', () => {
    const draft = { roomId: 7 as number | null, showInSignup: true, showInProgramme: true, signupOnly: false };
    setScheduleVisibility(draft, 'programme', false);
    expect(draft).toEqual({ roomId: null, showInSignup: true, showInProgramme: false, signupOnly: true });
    setScheduleVisibility(draft, 'programme', true);
    expect(draft.signupOnly).toBe(false);
    draft.roomId = 8;
    setScheduleVisibility(draft, 'signup', false);
    expect(draft.roomId).toBe(8);
  });
});
