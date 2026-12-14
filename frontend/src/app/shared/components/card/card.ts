import { Component, input } from '@angular/core';
import { NzCardModule } from 'ng-zorro-antd/card';

@Component({
  selector: 'app-card',
  imports: [NzCardModule],
  templateUrl: './card.html',
  styleUrl: './card.scss',
})
export class Card {
  readonly title = input<string>();
  readonly subtitle = input<string>();
  readonly hoverable = input(false);
}
