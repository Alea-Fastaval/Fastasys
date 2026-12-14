import { Component, signal, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { NzStepsModule } from 'ng-zorro-antd/steps';
import { IconControl, StepControls, StepsControls, Card, Button, Input } from '@shared/components';

@Component({
  selector: 'app-signup',
  imports: [IconControl, StepControls, StepsControls, Input, FormsModule, Card, NzStepsModule, Button],
  templateUrl: './signup.html',
  styleUrl: './signup.scss',
})
export class SignupComponent {
  private readonly http = inject(HttpClient);

  formData = {
    firstName: '',
    lastName: '',
    email: '',
    phone: '',
    city: '',
  };

  readonly step = signal(0);
  submitted = signal(false);

  public submitSignup(): void {
    if (!this.formData.email) return;

    this.http
      .post('/api/signup/submit', {
        email: this.formData.email,
        formDataJson: JSON.stringify(this.formData),
      })
      .subscribe(() => {
        this.submitted.set(true);
      });
  }
}
