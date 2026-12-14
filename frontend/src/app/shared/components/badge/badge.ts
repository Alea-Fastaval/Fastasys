import { CommonModule } from '@angular/common';
import { Component, input } from '@angular/core';
import { NzTagModule } from 'ng-zorro-antd/tag';

@Component({
  selector: 'app-badge',
  imports: [CommonModule, NzTagModule],
  templateUrl: './badge.html',
  styleUrl: './badge.scss',
})
export class Badge {
  readonly variant = input<'primary' | 'success' | 'warning' | 'danger' | 'neutral'>('neutral');
}
