import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { SignupStatus } from '@shared/types/signup-settings.types';
import type { JsonObject, SignupTexts } from '@shared/types/signup.types';
import { type Observable, catchError, map, of, switchMap, throwError } from 'rxjs';

export type SignupLanguage = 'da' | 'en';
export type SignupDraft = Record<string, JsonObject>;

export interface SignupCredentials {
  id: number;
  password?: string;
  accessSession?: string;
}

export interface SignupIssue extends JsonObject {
  type: string;
}

export interface SignupResult {
  errors: Record<string, SignupIssue[]>;
  categories: Record<string, JsonObject[]>;
  total: number;
  paid: number;
  juniorAdmission?: 'accepted' | 'reserve';
}

export interface SignupQuote {
  total: number | null;
  paid: number | null;
  state?: string | null;
}

export interface SignupSubmit {
  result: SignupResult;
  token: string | null;
}

export type StaffTestEmailStatus =
  | 'sent'
  | 'uncertain'
  | 'invalidStaffEmail'
  | 'testDeliveryUnavailable'
  | 'reviewChanged'
  | 'templateNeedsReview'
  | 'testAlreadyAttempted'
  | 'failed';

export interface SignupReceipt {
  result: SignupResult;
  registrationLink?: string;
  paymentLink?: string;
  paymentSimulation?: boolean;
  confirmationQueued?: boolean;
  testEmailStatus?: StaffTestEmailStatus;
  info: { id: number; password: string | null } | null;
}

export interface SignupPrefill {
  id: number | null;
  signup: JsonObject;
  warnings: SignupIssue[];
  errors: SignupIssue[];
  registrationLink?: string;
  quoteAccess?: string;
  paymentLink?: string;
  retainedFood?: SignupRetainedFood[];
  assignedJuniorGroupIds?: number[];
}

export interface SignupPageLink {
  key: string;
  slug: SignupTexts | null;
  order: number;
}

export interface SignupActivity {
  id: number;
  type: 'Scenario' | 'Quest' | 'BoardGame' | 'Junior' | 'System';
  title: SignupTexts;
  description: SignupTexts;
  contentWarnings?: SignupTexts;
  canSignUp: boolean;
  isTimeExclusive: boolean;
  hasGameMasters: boolean;
  minAge: number | null;
  maxAge?: number | null;
  wordPressId: number;
  playerLanguage: SignupActivityLanguage;
  gameMasterLanguage: SignupActivityLanguage;
  maxSignups: number;
  maxPlayersPerTeam: number;
}

type SignupActivityLanguage = 'Danish' | 'English' | 'DanishAndEnglish';

export interface SignupRun {
  id: number;
  activityId: number;
  day: string;
  startsAt: string;
  endsAt: string;
  playerSignups: number;
  additionalBlocks?: { startsAt: string; endsAt: string }[];
}

export interface SignupJuniorGroup {
  id: number;
  activityId: number;
  day: string;
  playerSignups: number;
  maxPlayerWishes: number;
  capacityDerived?: boolean;
  candidateWindows: { startsAt: string; endsAt: string }[];
}

export interface SignupFoodServing {
  id: number;
  date: string;
  mealPeriod: 'Breakfast' | 'Lunch' | 'Dinner';
  startsAt: string;
  endsAt: string;
  foodTypes: {
    id: number;
    name: SignupTexts;
    price: number;
    diet: 'Standard' | 'Vegetarian' | 'Vegan' | null;
    description?: SignupTexts;
  }[];
}

export interface SignupRetainedFood {
  foodTypeId: number;
  date: string;
  mealPeriod: SignupFoodServing['mealPeriod'] | null;
  name: SignupTexts;
  quantity: number;
  unitPrice: number;
}

export interface SignupWearItem {
  id: number;
  name: SignupTexts;
  description: SignupTexts;
  position: number;
  prices: { participantCategoryId: number; price: number }[];
  maxOrder: number;
  isRequired: boolean;
  variants: {
    variant: number;
    kinds: {
      kind: 'Model' | 'Design' | 'Color' | 'Size';
      attributes: { id: number; name: SignupTexts; position: number }[];
    }[];
  }[];
  images: { id: number; isForAll: boolean; attributeIds: number[] }[];
}

const endpoint = '/api/signup';

@Injectable({ providedIn: 'root' })
export class ParticipantSignupApi {
  private readonly http = inject(HttpClient);

  public status(): Observable<SignupStatus> {
    return this.http.get<SignupStatus>(`${endpoint}/status`, { cache: 'no-store' });
  }

  public pages(): Observable<SignupPageLink[]> {
    return this.http.get<SignupPageLink[]>(`${endpoint}/pages`);
  }

  public page(key: string): Observable<JsonObject> {
    return this.http.get<JsonObject>(`${endpoint}/pages/${encodeURIComponent(key)}`);
  }

  public staffPreviewPages(): Observable<{ key: string; data: JsonObject }[]> {
    return this.http.get<{ key: string; data: JsonObject }[]>('/api/management/signup-form/preview', {
      cache: 'no-store',
    });
  }

  public staffReview(signup: SignupDraft, lang: SignupLanguage): Observable<SignupResult> {
    return this.http.post<SignupResult>(
      '/api/management/signup-form/preview/review',
      { signup, lang },
      {
        cache: 'no-store',
      },
    );
  }

  public staffConfirmationEmail(
    signup: SignupDraft,
    lang: SignupLanguage,
    reviewedTotal: number,
    attemptId: string,
  ): Observable<{ status: 'sent' | 'uncertain' }> {
    return this.http.post<{ status: 'sent' | 'uncertain' }>(
      '/api/management/signup-form/preview/confirmation-email',
      { signup, lang, reviewedTotal, attemptId },
      { cache: 'no-store' },
    );
  }

  public configKeys(): Observable<string[]> {
    return this.http.get<string[]>(`${endpoint}/config`);
  }

  public config(key: string): Observable<JsonObject> {
    return this.http.get<JsonObject>(`${endpoint}/config/${encodeURIComponent(key)}`);
  }

  public food(): Observable<SignupFoodServing[]> {
    return this.http.get<SignupFoodServing[]>(`${endpoint}/food`);
  }

  public activities(): Observable<{
    activities: SignupActivity[];
    runs: SignupRun[];
    juniorGroups?: SignupJuniorGroup[];
  }> {
    return this.http.get<{ activities: SignupActivity[]; runs: SignupRun[]; juniorGroups?: SignupJuniorGroup[] }>(
      `${endpoint}/activities`,
    );
  }

  public wear(): Observable<SignupWearItem[]> {
    return this.http.get<SignupWearItem[]>(`${endpoint}/wear`);
  }

  public wearImageUrl(id: number): string {
    return `${endpoint}/wear-images/${id}`;
  }

  public load(id: number | string, password: string): Observable<SignupPrefill> {
    return this.http
      .post<SignupPrefill>(`${endpoint}/load`, { id, password })
      .pipe(catchError((error: unknown) => this.readRejection(error, isPrefillRejection)));
  }

  public loadBookmark(token: string): Observable<{ prefill: SignupPrefill; accessSession: string }> {
    return this.http
      .post<{ accessSession: string }>(`${endpoint}/access/redeem`, { token }, { cache: 'no-store' })
      .pipe(
        switchMap(({ accessSession }) =>
          this.http.post<SignupPrefill>(`${endpoint}/load`, { accessSession }, { cache: 'no-store' }).pipe(
            catchError((error: unknown) => this.readRejection(error, isPrefillRejection)),
            map(prefill => ({ prefill, accessSession })),
          ),
        ),
      );
  }

  public quote(signup: SignupDraft, lang: SignupLanguage, quoteAccess?: string): Observable<SignupQuote> {
    return this.http
      .post<SignupQuote>(`${endpoint}/quote`, { signup, lang, ...(quoteAccess ? { quoteAccess } : {}) })
      .pipe(catchError((error: unknown) => this.readRejection(error, isQuoteRejection)));
  }

  public submit(signup: SignupDraft, lang: SignupLanguage, info?: SignupCredentials): Observable<SignupSubmit> {
    return this.http
      .post<SignupSubmit>(`${endpoint}/submit`, { signup, lang, ...(info ? { info } : {}) })
      .pipe(catchError((error: unknown) => this.readRejection(error, isSubmitRejection)));
  }

  public confirm(token: string, info?: SignupCredentials): Observable<SignupReceipt> {
    return this.http
      .post<SignupReceipt>(`${endpoint}/confirm`, { token, ...(info ? { info } : {}) })
      .pipe(catchError((error: unknown) => this.readRejection(error, isConfirmRejection)));
  }

  // Validation and signup-state failures are returned as structured 4xx responses. Preserve their original page,
  // item and module identifiers for localized rendering; network and proxy failures are separate.
  private readRejection<T>(error: unknown, matches: (value: unknown) => value is T): Observable<T> {
    if (error instanceof HttpErrorResponse && error.status >= 400 && error.status < 500 && matches(error.error)) {
      return of(error.error);
    }
    return throwError(() => error);
  }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function hasResultRejection(value: unknown): value is Record<string, unknown> {
  return (
    isRecord(value) &&
    isRecord(value['result']) &&
    isRecord(value['result']['errors']) &&
    Object.keys(value['result']['errors']).length > 0 &&
    isRecord(value['result']['categories']) &&
    typeof value['result']['total'] === 'number' &&
    typeof value['result']['paid'] === 'number'
  );
}

function isQuoteRejection(value: unknown): value is SignupQuote {
  return isRecord(value) && value['total'] === null && value['paid'] === null && typeof value['state'] === 'string';
}

function isSubmitRejection(value: unknown): value is SignupSubmit {
  return hasResultRejection(value) && value['token'] === null;
}

function isConfirmRejection(value: unknown): value is SignupReceipt {
  return hasResultRejection(value) && value['info'] === null;
}

function isPrefillRejection(value: unknown): value is SignupPrefill {
  return (
    isRecord(value) &&
    value['id'] === null &&
    isRecord(value['signup']) &&
    Array.isArray(value['warnings']) &&
    Array.isArray(value['errors']) &&
    value['errors'].length > 0
  );
}
