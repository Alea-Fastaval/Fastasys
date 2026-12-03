import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';
import { UserProfile } from '@shared/types';
import { ChangePasswordDialog } from './change-password-dialog';

@Component({
  selector: 'app-profile',
  imports: [FormsModule, MatButtonModule, MatFormFieldModule, MatInputModule, Card, TranslatePipe],
  templateUrl: './profile.html',
  styles: `
    form {
      display: grid;
      max-width: 28rem;
      gap: 0.5rem;
      justify-items: start;
    }
    mat-form-field {
      width: 100%;
    }
    .password-actions {
      margin-top: 1rem;
    }
  `,
})
export class ProfileComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly dialog = inject(MatDialog);

  readonly profile = signal<UserProfile | null>(null);
  readonly saving = signal(false);
  readonly saved = signal(false);
  readonly passwordChanged = signal(false);
  readonly error = signal<'loadFailed' | 'saveFailed' | null>(null);

  ngOnInit(): void {
    this.http.get<UserProfile>('/api/profile').subscribe({
      next: profile => this.profile.set(profile),
      error: () => this.error.set('loadFailed'),
    });
  }

  public save(profile: UserProfile): void {
    if (this.saving()) return;

    this.saving.set(true);
    this.saved.set(false);
    this.error.set(null);
    this.auth.updateProfile(profile).subscribe({
      next: updated => {
        this.profile.set(updated);
        this.saving.set(false);
        this.saved.set(true);
      },
      error: () => {
        this.saving.set(false);
        this.error.set('saveFailed');
      },
    });
  }

  public openPasswordDialog(): void {
    this.passwordChanged.set(false);
    this.dialog
      .open<ChangePasswordDialog, undefined, boolean>(ChangePasswordDialog)
      .afterClosed()
      .subscribe(changed => {
        if (changed) this.passwordChanged.set(true);
      });
  }
}
