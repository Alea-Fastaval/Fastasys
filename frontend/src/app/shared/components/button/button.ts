import { CdkMenuTrigger } from '@angular/cdk/menu';
import { ConnectedPosition } from '@angular/cdk/overlay';
import { NgTemplateOutlet } from '@angular/common';
import { Component, TemplateRef, booleanAttribute, input } from '@angular/core';
import { RouterLink, UrlTree } from '@angular/router';
import { NzButtonComponent, NzButtonSize, NzButtonType } from 'ng-zorro-antd/button';
import { Icon } from '../icon/icon';
import { Tooltip } from '../tooltip/tooltip';

import { ButtonControl } from './button-control';
export type ButtonAppearance = 'primary' | 'secondary' | 'quiet' | 'danger';

@Component({
  selector: 'app-button',
  templateUrl: './button.html',
  styleUrl: './button.scss',
  imports: [ButtonControl, CdkMenuTrigger, NgTemplateOutlet, NzButtonComponent, Icon, RouterLink, Tooltip],
})
export class Button {
  readonly appearance = input<ButtonAppearance>('secondary');
  readonly type = input<'button' | 'submit' | 'reset'>('button');
  readonly size = input<NzButtonSize>('default');
  readonly disabled = input(false, { transform: booleanAttribute });
  readonly iconOnly = input(false, { transform: booleanAttribute });
  readonly pressed = input<boolean | null>(null);
  readonly expanded = input<boolean | null>(null);
  readonly icon = input<string>();
  readonly label = input<string>();
  readonly ariaLabel = input<string>();
  readonly ariaDescription = input<string>();
  readonly tooltip = input<string>();
  readonly route = input<string | readonly unknown[] | UrlTree | null>(null);
  readonly href = input<string | null>(null);
  readonly target = input<string>();
  readonly menu = input<TemplateRef<unknown> | null>(null);
  readonly menuPositions = input<ConnectedPosition[]>();

  public get accessibleLabel(): string | undefined {
    return this.ariaLabel() ?? (this.iconOnly() ? this.tooltip() : undefined);
  }

  public get nzType(): NzButtonType {
    const appearance = this.appearance();
    if (appearance === 'primary') return 'primary';
    if (appearance === 'quiet') return 'text';
    return 'default';
  }
}
