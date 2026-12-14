import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import type { ThemeType } from '@ant-design/icons-angular';
import { NzIconDirective } from 'ng-zorro-antd/icon';

@Component({
  selector: 'app-icon',
  imports: [NzIconDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[attr.aria-hidden]': 'ariaLabel ? null : "true"',
    '[attr.aria-label]': 'ariaLabel || null',
    '[attr.role]': 'ariaLabel ? "img" : null',
  },
  template: `<span nz-icon [nzType]="type" [nzTheme]="theme" aria-hidden="true"></span>`,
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
  @Input({ required: true }) type!: string;
  @Input() theme?: ThemeType;
  @Input() ariaLabel?: string;
}
