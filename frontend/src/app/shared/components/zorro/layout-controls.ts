import { Component, Input, booleanAttribute } from '@angular/core';
import { NzStepsModule } from 'ng-zorro-antd/steps';

@Component({
  selector: 'app-layout',
  styles: ':host { display: flex; }',
  template: '<ng-content />',
})
// eslint-disable-next-line @typescript-eslint/no-extraneous-class -- Shared layout owns the projected flex container.
export class Layout {}

@Component({
  selector: 'app-sider',
  host: { '[style.--sider-width]': '(collapsed ? collapsedWidth : width) + "px"' },
  styles: ':host { flex: 0 0 var(--sider-width); width: var(--sider-width); transition: width 0.2s, flex-basis 0.2s; }',
  template: '<ng-content />',
})
export class Sider {
  @Input() width = 224;
  @Input() collapsedWidth = 64;
  @Input({ transform: booleanAttribute }) collapsed = false;
}

@Component({
  selector: 'app-steps',
  imports: [NzStepsModule],
  template: `
    <nz-steps [nzCurrent]="current" [nzSize]="size">
      @for (title of titles; track $index) {
        <nz-step [nzTitle]="title" />
      }
    </nz-steps>
  `,
})
export class Steps {
  @Input({ required: true }) titles: readonly string[] = [];
  @Input() current = 0;
  @Input() size: 'small' | 'default' = 'default';
}
