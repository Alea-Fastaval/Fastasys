import { Directive } from '@angular/core';
import { NzIconDirective } from 'ng-zorro-antd/icon';
import { NzPopconfirmDirective } from 'ng-zorro-antd/popconfirm';

@Directive({
  selector: '[appIcon]',
  hostDirectives: [{ directive: NzIconDirective, inputs: ['nzType: type', 'nzTheme: theme'] }],
})
// eslint-disable-next-line @typescript-eslint/no-extraneous-class -- Uses Angular directive composition.
export class IconControl {}

@Directive({
  selector: '[appConfirmAction]',
  hostDirectives: [
    {
      directive: NzPopconfirmDirective,
      inputs: [
        'nzPopconfirmPlacement: placement',
        'nzPopconfirmTitle: confirmTitle',
        'nzOkText: okText',
        'nzCancelText: cancelText',
        'nzOkDanger: okDanger',
        'nzOkDisabled: okDisabled',
        'nzAutofocus: autofocus',
      ],
      outputs: ['nzOnConfirm: confirmed'],
    },
  ],
})
// eslint-disable-next-line @typescript-eslint/no-extraneous-class -- Uses Angular directive composition.
export class ConfirmAction {}
