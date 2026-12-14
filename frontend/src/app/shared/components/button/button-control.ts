import { Directive, input } from '@angular/core';
import type { ButtonAppearance } from './button';

/**
 * Native host for controls that must keep their own DOM position, such as a
 * submit button or a disclosure embedded in a table row.
 */
@Directive({
  selector: 'button[appButton]',
  host: {
    '[class.ant-btn]': 'appearance() !== "bare"',
    '[class.ant-btn-default]': 'appearance() === "secondary" || appearance() === "danger"',
    '[class.ant-btn-primary]': 'appearance() === "primary"',
    '[class.ant-btn-text]': 'appearance() === "quiet"',
    '[class.ant-btn-dangerous]': 'appearance() === "danger"',
    '[class.ant-btn-lg]': 'appearance() !== "bare" && size() === "large"',
    '[class.ant-btn-sm]': 'appearance() !== "bare" && size() === "small"',
  },
})
export class ButtonControl {
  readonly appearance = input<ButtonAppearance | 'bare'>('secondary');
  readonly size = input<'default' | 'small' | 'large'>('default');
}
