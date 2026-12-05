import { Component, Input } from '@angular/core';
import { NzAlertModule } from 'ng-zorro-antd/alert';

@Component({
  selector: 'app-alert',
  imports: [NzAlertModule],
  template: ` <nz-alert [nzType]="variant" [nzMessage]="message" /> `,
})
export class Alert {
  @Input({ required: true }) message!: string;
  @Input() variant: 'info' | 'success' | 'warning' | 'error' = 'info';
}
