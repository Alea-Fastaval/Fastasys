import { Directive } from '@angular/core';
import { NzInputDirective } from 'ng-zorro-antd/input';

@Directive({
  selector: 'input[appInput], textarea[appInput]',
  hostDirectives: [NzInputDirective],
})
// eslint-disable-next-line @typescript-eslint/no-extraneous-class -- Angular applies NzInputDirective through metadata.
export class Input {}
