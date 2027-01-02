import { Location } from '@angular/common';
import { Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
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

  constructor() {
    const route = inject(ActivatedRoute, { optional: true });
    if (route?.snapshot.fragment != null)
      inject(Location).replaceState(route.snapshot.data['recoveryClosed'] ? '/signup/recovery' : '/signup');
  }
}
