import { Component, booleanAttribute, input } from '@angular/core';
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
  host: { '[style.--sider-width]': '(collapsed() ? collapsedWidth() : width()) + "px"' },
  styles: ':host { flex: 0 0 var(--sider-width); width: var(--sider-width); transition: width 0.2s, flex-basis 0.2s; }',
  template: '<ng-content />',
})
export class Sider {
  readonly width = input(224);
  readonly collapsedWidth = input(64);
  readonly collapsed = input(false, { transform: booleanAttribute });
}

@Component({
  selector: 'app-steps',
  imports: [NzStepsModule],
  template: `
    <nz-steps [nzCurrent]="current()" [nzSize]="size()">
      @for (title of titles(); track $index) {
        <nz-step [nzTitle]="title" />
      }
    </nz-steps>
  `,
})
export class Steps {
  readonly titles = input.required<readonly string[]>();
  readonly current = input(0);
  readonly size = input<'small' | 'default'>('default');
}
