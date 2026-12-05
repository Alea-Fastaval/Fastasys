import { Button, Input } from '@shared/components';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NzModalRef } from 'ng-zorro-antd/modal';
import { TranslatePipe } from '@shared/pipes';

@Component({
  selector: 'app-change-password-dialog',
  imports: [Button, Input, FormsModule, TranslatePipe],
  templateUrl: './change-password-dialog.html',
  styles: `
    .dialog-fields {
      display: grid;
      gap: 0.5rem;
    }
  `,
})
export class ChangePasswordDialog {
  private readonly http = inject(HttpClient);
  private readonly dialogRef = inject(NzModalRef<ChangePasswordDialog, boolean>);

  public currentPassword = '';
  public newPassword = '';
  readonly saving = signal(false);
  readonly error = signal<'wrongCurrentPassword' | 'newPasswordTooLong' | 'passwordChangeFailed' | null>(null);

  public cancel(): void {
    if (!this.saving()) this.dialogRef.close();
  }

  public changePassword(): void {
    if (this.saving() || !this.currentPassword || !this.newPassword.trim()) return;

    this.error.set(null);
    this.saving.set(true);

    this.http
      .put<null>('/api/profile/password', { currentPassword: this.currentPassword, newPassword: this.newPassword })
      .subscribe({
        next: () => this.dialogRef.close(true),
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);

          const code: unknown = error.status === 400 ? error.error?.code : null;
          this.error.set(
            code === 'wrongCurrentPassword' || code === 'newPasswordTooLong' ? code : 'passwordChangeFailed',
          );
        },
      });
  }
}
