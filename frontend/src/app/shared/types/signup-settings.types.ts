// Whether the public signup is open, with the dates behind it (GET /api/signup/status). Dates are Danish calendar days
// ("2027-02-01"); signupOpensAt and juniorSignupStart are UTC instants.
export interface SignupStatus {
  isSignupOpen: boolean;
  publicSignupReleased?: boolean;
  isLateSignup: boolean;
  isJuniorSignupOpen: boolean;
  signupStart: string | null;
  signupEnd: string | null;
  juniorSignupStart: string | null;
  conventionStart: string | null;
  conventionEnd: string | null;
  payByDay: string | null;
  signupOpensAt?: string | null;
  isSignupFinished?: boolean;
}

// Copenhagen opening time and the resulting calendar status (GET /api/management/signup-settings)
export interface SignupSettings {
  status: SignupStatus;
  datesRevision: number;
  publicReleaseRevision?: number;
  signupStartLocal: string | null;
  juniorSignupStartLocal: string | null;
}

export interface UpdateSignupDates {
  revision: number;
  signupStartLocal: string | null;
  signupEnd: string | null;
  juniorSignupStartLocal: string | null;
  conventionStart: string | null;
  conventionEnd: string | null;
  payByDay: string | null;
}

// A signup that was sent but never confirmed (GET /api/management/signup-submissions). Name and email are what the
// person typed ("" when missing); participantId is the participant who edited their signup, null for a new one.
// createdAt is a UTC instant.
export interface UnconfirmedSignupSubmission {
  id: number;
  createdAt: string;
  language: string;
  participantId: number | null;
  name: string;
  email: string;
}

export interface DeletedSignupSubmissions {
  deleted: number;
}

// POST /api/management/signup-reset (Admin only); confirm is the previous system's "one-way street" checkbox
export interface ResetSignup {
  confirm: boolean;
}

export interface ResetSignupResult {
  deletedParticipants: number;
  deletedSubmissions: number;
}
