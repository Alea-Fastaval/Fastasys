import { Component, input } from '@angular/core';
import { NzDividerModule } from 'ng-zorro-antd/divider';

@Component({
  selector: 'app-divider',
  imports: [NzDividerModule],
  template: '<nz-divider [class.compact]="compact()" />',
  host: { role: 'separator' },
  styles: `
    .compact {
      margin: var(--fs-space-2) 0;
    }
  `,
})
export class Divider {
  readonly compact = input(false);
}
