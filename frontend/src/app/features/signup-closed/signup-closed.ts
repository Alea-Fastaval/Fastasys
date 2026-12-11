import { Component } from '@angular/core';
import { Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';

@Component({
  selector: 'app-signup-closed',
  imports: [Card, TranslatePipe],
  template: `
    <app-card>
      <h1>{{ 'nav.signup' | translate }}</h1>
      <p>{{ messageKey | translate }}</p>
    </app-card>
  `,
  styles: `
    :host {
      display: block;
      max-inline-size: 40rem;
      margin-inline: auto;
    }
  `,
})
export class SignupClosedComponent {
  public readonly messageKey = 'publicSignupUnavailable.message';
}
