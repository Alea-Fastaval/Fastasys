import { CdkMenuTrigger } from '@angular/cdk/menu';
import { ConnectedPosition } from '@angular/cdk/overlay';
import { NgTemplateOutlet } from '@angular/common';
import { Component, Input, TemplateRef, booleanAttribute } from '@angular/core';
import { RouterLink, UrlTree } from '@angular/router';
import { NzButtonComponent, NzButtonSize, NzButtonType } from 'ng-zorro-antd/button';
import { NzIconModule } from 'ng-zorro-antd/icon';

import { ButtonControl } from './button-control';
export type ButtonAppearance = 'primary' | 'secondary' | 'quiet' | 'danger';

@Component({
  selector: 'app-button',
  templateUrl: './button.html',
  styleUrl: './button.scss',
  imports: [ButtonControl, CdkMenuTrigger, NgTemplateOutlet, NzButtonComponent, NzIconModule, RouterLink],
})
export class Button {
  @Input() appearance: ButtonAppearance = 'secondary';
  @Input() type: 'button' | 'submit' | 'reset' = 'button';
  @Input() size: NzButtonSize = 'default';
  @Input({ transform: booleanAttribute }) disabled = false;
  @Input({ transform: booleanAttribute }) iconOnly = false;
  @Input() pressed: boolean | null = null;
  @Input() expanded: boolean | null = null;
  @Input() icon?: string;
  @Input() label?: string;
  @Input() ariaLabel?: string;
  @Input() ariaDescription?: string;
  @Input() tooltip?: string;
  @Input() route: string | readonly unknown[] | UrlTree | null = null;
  @Input() href: string | null = null;
  @Input() target?: string;
  @Input() menu: TemplateRef<unknown> | null = null;
  @Input() menuPositions?: ConnectedPosition[];

  public get accessibleLabel(): string | undefined {
    return this.ariaLabel ?? (this.iconOnly ? this.tooltip : undefined);
  }

  public get nzType(): NzButtonType {
    if (this.appearance === 'primary') return 'primary';
    if (this.appearance === 'quiet') return 'text';
    return 'default';
  }
}
