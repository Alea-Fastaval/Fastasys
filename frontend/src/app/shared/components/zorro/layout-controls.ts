import { ChangeDetectorRef, Directive, Input, OnChanges, SimpleChanges, booleanAttribute, inject } from '@angular/core';
import { NzSiderComponent } from 'ng-zorro-antd/layout';
import { NzStepsComponent, NzStepComponent } from 'ng-zorro-antd/steps';
import { forwardInputChanges } from './apply-inputs';

@Directive({ selector: 'nz-sider[appSider]' })
export class SiderControls implements OnChanges {
  private readonly control = inject(NzSiderComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() public set theme(value: NzSiderComponent['nzTheme']) {
    this.control.nzTheme = value;
  }
  @Input() public set width(value: NzSiderComponent['nzWidth']) {
    this.control.nzWidth = value;
  }
  @Input() public set collapsedWidth(value: NzSiderComponent['nzCollapsedWidth']) {
    this.control.nzCollapsedWidth = value;
  }
  @Input({ transform: booleanAttribute }) public set collapsed(value: NzSiderComponent['nzCollapsed']) {
    this.control.nzCollapsed = value;
  }
  @Input() public set trigger(value: NzSiderComponent['nzTrigger']) {
    this.control.nzTrigger = value;
  }
  @Input({ transform: booleanAttribute }) public set collapsible(value: NzSiderComponent['nzCollapsible']) {
    this.control.nzCollapsible = value;
  }

  ngOnChanges(changes: SimpleChanges): void {
    forwardInputChanges(
      changes,
      {
        theme: 'nzTheme',
        width: 'nzWidth',
        collapsedWidth: 'nzCollapsedWidth',
        collapsed: 'nzCollapsed',
        trigger: 'nzTrigger',
        collapsible: 'nzCollapsible',
      },
      mapped => this.control.ngOnChanges(mapped),
    );
    this.cdr.markForCheck();
  }
}

@Directive({ selector: 'nz-steps[appSteps]' })
export class StepsControls implements OnChanges {
  private readonly control = inject(NzStepsComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() public set current(value: NzStepsComponent['nzCurrent']) {
    this.control.nzCurrent = value;
  }
  @Input() public set size(value: NzStepsComponent['nzSize']) {
    this.control.nzSize = value;
  }

  ngOnChanges(changes: SimpleChanges): void {
    forwardInputChanges(
      changes,
      {
        current: 'nzCurrent',
        size: 'nzSize',
      },
      mapped => this.control.ngOnChanges(mapped),
    );
    this.cdr.markForCheck();
  }
}

@Directive({ selector: 'nz-step[appStep]' })
export class StepControls {
  private readonly control = inject(NzStepComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() public set title(value: NzStepComponent['nzTitle']) {
    this.control.nzTitle = value;
    this.cdr.markForCheck();
  }
}
