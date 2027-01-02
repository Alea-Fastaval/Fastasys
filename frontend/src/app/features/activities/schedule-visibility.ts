interface VisibilityDraft {
  roomId: number | null;
  showInSignup?: boolean;
  showInProgramme?: boolean;
  signupOnly?: boolean;
}

// A deliberate signup-only action is distinct from a programme checkbox that
// defaults off for staff without publication rights.
export function setScheduleVisibility(
  draft: VisibilityDraft,
  kind: 'signup' | 'programme' | 'signupOnly',
  enabled: boolean,
): void {
  if (kind === 'signup') {
    draft.showInSignup = enabled;
    if (!enabled) draft.signupOnly = false;
  } else if (kind === 'programme') {
    draft.showInProgramme = enabled;
    draft.signupOnly = !enabled && draft.showInSignup !== false;
  } else {
    draft.signupOnly = enabled && draft.showInSignup !== false && draft.showInProgramme === false;
  }
  if (draft.signupOnly) draft.roomId = null;
}
