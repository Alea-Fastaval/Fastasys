import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NzModalModule, NzModalService } from 'ng-zorro-antd/modal';
import { Card, Button, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { UserProfile } from '@shared/types';
import { ChangePasswordDialog } from './change-password-dialog';

@Component({
  selector: 'app-profile',
  imports: [NzModalModule, Button, Input, FormsModule, Card, TranslatePipe],
  templateUrl: './profile.html',
  styleUrl: './profile.scss',
})
export class ProfileComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly dialog = inject(NzModalService);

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
      .create<ChangePasswordDialog, undefined, boolean>({
        nzContent: ChangePasswordDialog,
        nzTitle: this.translation.translate('profile.changePassword'),
        nzFooter: null,
        nzOnCancel: dialog => (dialog.saving() ? false : undefined),
      })
      .afterClose.subscribe(changed => {
        if (changed === true) this.passwordChanged.set(true);
      });
  }
}
