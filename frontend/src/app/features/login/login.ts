import { Button, Input, Card } from '@shared/components';
import { Component, signal, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { AuthService } from '@shared/services';
import { TranslatePipe } from '@shared/pipes';

@Component({
  selector: 'app-login',
  imports: [Button, Input, Card, CommonModule, FormsModule, TranslatePipe],
  templateUrl: './login.html',
  styleUrl: './login.scss',
})
export class LoginComponent {
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  public username = '';
  public password = '';
  public newPassword = '';
  public confirmPassword = '';
  public readonly changingTemporaryPassword = signal(false);
  public readonly hidePassword = signal<boolean>(true);
  public readonly loading = signal<boolean>(false);
  public readonly errorMessage = signal<string>('');

  public onSubmit(): void {
    if (this.loading() || !this.username || !this.password) return;

    if (
      this.changingTemporaryPassword() &&
      (this.newPassword.length < 12 || this.newPassword !== this.confirmPassword)
    ) {
      this.errorMessage.set('auth.invalidNewPassword');
      return;
    }

    this.loading.set(true);
    this.errorMessage.set('');

    this.authService
      .login({
        username: this.username,
        password: this.password,
        newPassword: this.changingTemporaryPassword() ? this.newPassword : undefined,
      })
      .subscribe({
        next: () => {
          this.loading.set(false);
          this.password = this.newPassword = this.confirmPassword = '';
          const returnUrl = this.route.snapshot.queryParamMap.get('returnUrl') ?? '/';
          const localPath = returnUrl.startsWith('/') && !returnUrl.startsWith('//') && !returnUrl.includes('\\');
          void this.router.navigateByUrl(localPath ? returnUrl : '/');
        },
        error: err => {
          this.loading.set(false);
          if (err.status === 409 && err.error?.code === 'temporaryPasswordChangeRequired') {
            this.changingTemporaryPassword.set(true);
            this.hidePassword.set(true);
          } else if (err.error?.code === 'invalidNewPassword') {
            this.errorMessage.set('auth.invalidNewPassword');
          } else {
            this.changingTemporaryPassword.set(false);
            this.password = this.newPassword = this.confirmPassword = '';
            this.errorMessage.set('auth.invalidCredentials');
          }
        },
      });
  }
}
