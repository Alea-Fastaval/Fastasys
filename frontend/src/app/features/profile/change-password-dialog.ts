import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { TranslatePipe } from '@shared/pipes';

@Component({
  selector: 'app-change-password-dialog',
  imports: [FormsModule, MatButtonModule, MatDialogModule, MatFormFieldModule, MatInputModule, TranslatePipe],
  templateUrl: './change-password-dialog.html',
  styles: `
    mat-dialog-content {
      display: grid;
      gap: 0.5rem;
    }
  `,
})
export class ChangePasswordDialog {
  private readonly http = inject(HttpClient);
  private readonly dialogRef = inject(MatDialogRef<ChangePasswordDialog, boolean>);

  public currentPassword = '';
  public newPassword = '';
  readonly saving = signal(false);
  readonly error = signal<'wrongCurrentPassword' | 'newPasswordTooLong' | 'passwordChangeFailed' | null>(null);

  public changePassword(): void {
    if (this.saving() || !this.currentPassword || !this.newPassword.trim()) return;

    this.error.set(null);
    this.saving.set(true);
    this.dialogRef.disableClose = true;
    this.http
      .put<null>('/api/profile/password', { currentPassword: this.currentPassword, newPassword: this.newPassword })
      .subscribe({
        next: () => this.dialogRef.close(true),
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          this.dialogRef.disableClose = false;
          const code: unknown = error.status === 400 ? error.error?.code : null;
          this.error.set(
            code === 'wrongCurrentPassword' || code === 'newPasswordTooLong' ? code : 'passwordChangeFailed',
          );
        },
      });
  }
}
