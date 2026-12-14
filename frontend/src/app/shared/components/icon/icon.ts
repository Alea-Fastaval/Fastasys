import { Component, input } from '@angular/core';
import { NzIconDirective } from 'ng-zorro-antd/icon';

@Component({
  selector: 'app-icon',
  imports: [NzIconDirective],
  host: {
    '[attr.aria-hidden]': 'ariaLabel() ? null : "true"',
    '[attr.aria-label]': 'ariaLabel() || null',
    '[attr.role]': 'ariaLabel() ? "img" : null',
  },
  template: `<span nz-icon [nzType]="type()" aria-hidden="true"></span>`,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
      align-items: center;
      justify-content: center;
      line-height: 0;
      vertical-align: -0.125em;
    }
  `,
})
export class Icon {
  readonly type = input.required<string>();
  readonly ariaLabel = input<string>();
}
