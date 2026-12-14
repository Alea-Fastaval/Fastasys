import { Button, Card, dialogProviders, Dialogs, Input } from '@shared/components';
import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { UserProfile } from '@shared/types';
import { ChangePasswordDialog } from './change-password-dialog';

@Component({
  selector: 'app-profile',
  imports: [Button, Input, FormsModule, Card, TranslatePipe],
  providers: dialogProviders,
  templateUrl: './profile.html',
  styleUrl: './profile.scss',
})
export class ProfileComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly dialog = inject(Dialogs);

  private readonly translation = inject(TranslationService);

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
      .open<ChangePasswordDialog, undefined, boolean>({
        content: ChangePasswordDialog,
        title: this.translation.translate('profile.changePassword'),
        canClose: dialog => !dialog.saving(),
      })
      .afterClose.subscribe(changed => {
        if (changed === true) this.passwordChanged.set(true);
      });
  }
}
