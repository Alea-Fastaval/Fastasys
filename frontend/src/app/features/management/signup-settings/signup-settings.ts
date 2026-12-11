import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { NzCheckboxModule } from 'ng-zorro-antd/checkbox';
import { Button, Card, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { SignupSettings, UpdateSignupDates, UpdateSignupSettings } from '@shared/types';
import { SignupConfigComponent } from '../signup-config/signup-config';

type DateField = Exclude<keyof UpdateSignupDates, 'revision'>;
type DatesForm = Record<DateField, string>;

export type SignupStatusKey = 'open' | 'openLate' | 'closedSwitchedOff' | 'closedNoStart' | 'closedBeforeStart';

// Why the signup is open or closed (agreed 2026-11-24: open only when switched on AND the opening day has begun).
// When it's switched on but closed, the opening day hasn't begun yet, or it isn't set.
export function signupStatusKey(settings: SignupSettings): SignupStatusKey {
  if (settings.status.isSignupOpen) return settings.status.isLateSignup ? 'openLate' : 'open';
  if (!settings.isOpen) return 'closedSwitchedOff';
  return settings.status.signupStart ? 'closedBeforeStart' : 'closedNoStart';
}

@Component({
  selector: 'app-signup-settings',
  imports: [Button, FormsModule, NzCheckboxModule, Card, Input, SignupConfigComponent, TranslatePipe],
  templateUrl: './signup-settings.html',
  styleUrl: './signup-settings.scss',
})
export class SignupSettingsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly url = '/api/management/signup-settings';
  public readonly loaded = signal(false);
  public readonly loading = signal(false);
  public readonly busy = signal(false);
  public readonly error = signal<string | null>(null);
  public readonly updated = signal(false);
  public readonly datesUpdated = signal(false);
  public readonly dateFields: { key: DateField; label: string; type: 'date' | 'datetime-local' }[] = [
    { key: 'signupStart', label: 'signupStart', type: 'date' },
    { key: 'signupEnd', label: 'signupEnd', type: 'date' },
    { key: 'juniorSignupStartLocal', label: 'juniorSignupStart', type: 'datetime-local' },
    { key: 'conventionStart', label: 'conventionStart', type: 'date' },
    { key: 'conventionEnd', label: 'conventionEnd', type: 'date' },
    { key: 'payByDay', label: 'payByDay', type: 'date' },
  ];
  public dates: DatesForm = {
    signupStart: '',
    signupEnd: '',
    juniorSignupStartLocal: '',
    conventionStart: '',
    conventionEnd: '',
    payByDay: '',
  };

  public readonly settings = signal<SignupSettings | null>(null);
  // The switch in the form; sent with update()
  public isOpen = false;

  public readonly statusKey = signupStatusKey;

  public ngOnInit(): void {
    this.load();
  }

  public load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.http.get<SignupSettings>(this.url).subscribe({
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

  // Only a change can be sent
  public canSubmit(): boolean {
    return this.loaded() && !this.loading() && !this.busy() && this.isOpen !== this.settings()?.isOpen;
  }

  public submit(): void {
    if (!this.canSubmit()) return;
    this.update();
  }

  public update(): void {
    const values: UpdateSignupSettings = { isOpen: this.isOpen };
    this.busy.set(true);
    this.error.set(null);
    this.updated.set(false);
    this.http.put<SignupSettings>(this.url, values).subscribe({
      next: settings => {
        const previous = this.settings();
        const hadDateEdits =
          previous && this.dateFields.some(({ key }) => this.dates[key] !== this.dateValues(previous)[key]);
        if (previous?.datesRevision !== settings.datesRevision && hadDateEdits) {
          this.error.set('staleDates');
          this.isOpen = settings.isOpen;
          this.settings.set({ ...previous, isOpen: settings.isOpen });
        } else {
          this.settings.set(settings);
          this.isOpen = settings.isOpen;
          if (!hadDateEdits) this.dates = this.dateValues(settings);
        }
        this.busy.set(false);
        this.updated.set(true);
      },
      error: (error: HttpErrorResponse) => {
        this.error.set(this.saveError(error));
        this.busy.set(false);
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
      signupStart: date.signupStart || null,
      signupEnd: date.signupEnd || null,
      juniorSignupStartLocal: date.juniorSignupStartLocal || null,
      conventionStart: date.conventionStart || null,
      conventionEnd: date.conventionEnd || null,
      payByDay: date.payByDay || null,
    };
    this.busy.set(true);
    this.error.set(null);
    this.datesUpdated.set(false);
    this.http.put<SignupSettings>(this.url + '/dates', request).subscribe({
      next: settings => {
        const unsavedSwitch = this.isOpen !== saved.isOpen;
        this.settings.set(settings);
        this.dates = this.dateValues(settings);
        if (!unsavedSwitch) this.isOpen = settings.isOpen;
        this.busy.set(false);
        this.datesUpdated.set(true);
      },
      error: (error: HttpErrorResponse) => {
        this.error.set(this.saveError(error));
        this.busy.set(false);
      },
    });
  }

  private saveError(error: HttpErrorResponse): string {
    if (error.status === 403) return 'forbidden';
    if (error.error?.code === 'would_open') return 'wouldOpen';
    if (error.status === 409) return 'staleDates';
    if (error.error?.code === 'date_order') return 'invalidDateOrder';
    if (error.status === 400) return 'invalidDates';
    return 'updateFailed';
  }

  private dateValues(settings: SignupSettings): DatesForm {
    return {
      signupStart: settings.status.signupStart ?? '',
      signupEnd: settings.status.signupEnd ?? '',
      juniorSignupStartLocal: settings.juniorSignupStartLocal?.slice(0, 16) ?? '',
      conventionStart: settings.status.conventionStart ?? '',
      conventionEnd: settings.status.conventionEnd ?? '',
      payByDay: settings.status.payByDay ?? '',
    };
  }

  private show(settings: SignupSettings): void {
    this.settings.set(settings);
    this.isOpen = settings.isOpen;
    this.dates = this.dateValues(settings);
    this.updated.set(false);
    this.datesUpdated.set(false);
  }
}
