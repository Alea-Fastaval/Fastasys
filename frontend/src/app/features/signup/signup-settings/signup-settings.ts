import { SignupAdminApi } from '../signup-admin-api';
import { FestivalYearService } from '@shared/services/festival-year.service';
import { AuthService } from '@shared/services';
import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Button, Card, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { SignupSettings, UpdateSignupDates } from '@shared/types';
import { SignupConfigComponent } from '../signup-config/signup-config';

type DateField = Exclude<keyof UpdateSignupDates, 'revision'>;
type DatesForm = Record<DateField, string>;

export type SignupStatusKey =
  'open' | 'openLate' | 'closedNoStart' | 'closedNoEnd' | 'closedBeforeStart' | 'closedAfterEnd';

export function signupStatusKey(settings: SignupSettings): SignupStatusKey {
  const status = settings.status;
  if (status.isSignupOpen) return status.isLateSignup ? 'openLate' : 'open';
  if (!settings.signupStartLocal) return 'closedNoStart';
  if (!status.signupEnd && !status.conventionEnd) return 'closedNoEnd';
  return status.isSignupFinished ? 'closedAfterEnd' : 'closedBeforeStart';
}

// A Copenhagen wall-clock value is already in the right time zone. Do not send it through browser-local Date.
export const signupLocalInput = (value: string | null): string =>
  value?.slice(0, 19).replace(/(T\d{2}:\d{2}):00$/, '$1') ?? '';

@Component({
  selector: 'app-signup-settings',
  imports: [Button, FormsModule, Card, Input, SignupConfigComponent, TranslatePipe],
  templateUrl: './signup-settings.html',
  styleUrl: './signup-settings.scss',
})
export class SignupSettingsComponent implements OnInit {
  private readonly api = inject(SignupAdminApi);
  private readonly festivalYear = inject(FestivalYearService);
  private readonly auth = inject(AuthService);
  public readonly releaseConfirmation = signal<boolean | null>(null);
  public canManageRelease(): boolean {
    return this.auth.currentUser()?.roles.includes('Admin') === true && !this.auth.accessPreview();
  }
  public readonly loaded = signal(false);
  public readonly loading = signal(false);
  public readonly busy = signal(false);
  public readonly error = signal<string | null>(null);
  public readonly datesUpdated = signal(false);
  public readonly dateFields: { key: DateField; label: string; type: 'date' | 'datetime-local' }[] = [
    { key: 'signupStartLocal', label: 'signupStart', type: 'datetime-local' },
    { key: 'signupEnd', label: 'signupEnd', type: 'date' },
    { key: 'juniorSignupStartLocal', label: 'juniorSignupStart', type: 'datetime-local' },
    { key: 'conventionStart', label: 'conventionStart', type: 'date' },
    { key: 'conventionEnd', label: 'conventionEnd', type: 'date' },
    { key: 'payByDay', label: 'payByDay', type: 'date' },
  ];
  public dates: DatesForm = {
    signupStartLocal: '',
    signupEnd: '',
    juniorSignupStartLocal: '',
    conventionStart: '',
    conventionEnd: '',
    payByDay: '',
  };

  public readonly settings = signal<SignupSettings | null>(null);
  public readonly statusKey = signupStatusKey;
  public readonly displayOpening = (value: string | null): string => signupLocalInput(value).replace('T', ' ');

  public ngOnInit(): void {
    this.load();
  }

  public load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.api.settings().subscribe({
      next: settings => {
        this.show(settings);
        this.loaded.set(true);
        this.loading.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.error.set(error.status === 403 ? 'forbidden' : 'loadFailed');
        this.loading.set(false);
      },
    });
  }

  public canSaveDates(): boolean {
    const saved = this.settings();
    if (!saved || this.busy() || this.loading() || this.error() === 'staleDates') return false;
    const original = this.dateValues(saved);
    return this.dateFields.some(({ key }) => this.dates[key] !== original[key]);
  }

  public saveDates(): void {
    const saved = this.settings();
    if (!saved || !this.canSaveDates()) return;
    const date = this.dates;
    const request: UpdateSignupDates = {
      revision: saved.datesRevision,
      signupStartLocal: date.signupStartLocal || null,
      signupEnd: date.signupEnd || null,
      juniorSignupStartLocal: date.juniorSignupStartLocal || null,
      conventionStart: date.conventionStart || null,
      conventionEnd: date.conventionEnd || null,
      payByDay: date.payByDay || null,
    };
    this.busy.set(true);
    this.error.set(null);
    this.datesUpdated.set(false);
    this.releaseConfirmation.set(null);
    this.api.updateDates(request).subscribe({
      next: settings => {
        this.settings.set(settings);
        this.festivalYear.set(
          settings.status.conventionStart ? Number(settings.status.conventionStart.slice(0, 4)) : null,
        );
        this.dates = this.dateValues(settings);
        this.busy.set(false);
        this.datesUpdated.set(true);
      },
      error: (error: HttpErrorResponse) => {
        this.error.set(this.saveError(error));
        this.busy.set(false);
      },
    });
  }

  public confirmRelease(): void {
    const settings = this.settings();
    const enabled = this.releaseConfirmation();
    if (!settings || enabled === null || !this.canManageRelease() || this.busy() || this.canSaveDates()) return;
    this.busy.set(true);
    this.error.set(null);
    this.releaseConfirmation.set(null);
    this.api
      .updatePublicRelease({
        enabled,
        releaseRevision: settings.publicReleaseRevision ?? 0,
        datesRevision: settings.datesRevision,
      })
      .subscribe({
        next: updated => {
          this.show(updated);
          this.busy.set(false);
        },
        error: (error: HttpErrorResponse) => {
          this.error.set(
            error.error?.code === 'release_schedule_required' ? 'releaseScheduleRequired' : this.saveError(error),
          );
          this.busy.set(false);
        },
      });
  }

  private saveError(error: HttpErrorResponse): string {
    if (error.status === 403) return 'forbidden';
    if (error.error?.code === 'nonexistent_local_time') return 'nonexistentLocalTime';
    if (error.status === 409) return 'staleDates';
    if (error.error?.code === 'date_order') return 'invalidDateOrder';
    if (error.status === 400) return 'invalidDates';
    return 'updateFailed';
  }

  private dateValues(settings: SignupSettings): DatesForm {
    return {
      signupStartLocal: signupLocalInput(settings.signupStartLocal),
      signupEnd: settings.status.signupEnd ?? '',
      juniorSignupStartLocal: signupLocalInput(settings.juniorSignupStartLocal),
      conventionStart: settings.status.conventionStart ?? '',
      conventionEnd: settings.status.conventionEnd ?? '',
      payByDay: settings.status.payByDay ?? '',
    };
  }

  private show(settings: SignupSettings): void {
    this.settings.set(settings);
    this.dates = this.dateValues(settings);
    this.datesUpdated.set(false);
    this.releaseConfirmation.set(null);
  }
}
