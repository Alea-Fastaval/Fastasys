import { Checkbox } from '../../../shared/components/checkbox/checkbox';
import { Component, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { NotificationOutlet, Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { ResetSignup, ResetSignupResult } from '@shared/types';

type Message = 'reset' | 'notConfirmed' | 'resetFailed' | 'forbidden';

// The previous system "Nulstil tilmelding" (admin/reset, showconfirmreset.phtml): deletes every participant and every signup, so a
// new year's signup starts empty. Only for the Admin role. As in the previous system, the button can be pressed without the
// checkbox, and then nothing is deleted.
@Component({
  selector: 'app-signup-reset',
  imports: [NotificationOutlet, Checkbox, Button, Card, FormsModule, TranslatePipe],
  templateUrl: './signup-reset.html',
  styleUrl: './signup-reset.scss',
})
export class SignupResetComponent {
  private readonly http = inject(HttpClient);

  public confirmed = false;
  public readonly busy = signal(false);
  public readonly message = signal<Message | null>(null);

  public submit(): void {
    if (this.busy()) return;
    const values: ResetSignup = { confirm: this.confirmed };
    this.busy.set(true);
    this.message.set(null);
    this.http.post<ResetSignupResult>('/api/management/signup-reset', values).subscribe({
      next: () => {
        this.confirmed = false;
        this.message.set('reset');
        this.busy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.message.set(error.status === 400 ? 'notConfirmed' : error.status === 403 ? 'forbidden' : 'resetFailed');
        this.busy.set(false);
      },
    });
  }

  public isError(message: Message): boolean {
    return message !== 'reset';
  }
}
