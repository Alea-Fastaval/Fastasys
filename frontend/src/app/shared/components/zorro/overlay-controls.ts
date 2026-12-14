import { NgTemplateOutlet } from '@angular/common';
import { Component, ContentChild, TemplateRef, booleanAttribute, input, output } from '@angular/core';
import { NzDrawerModule } from 'ng-zorro-antd/drawer';
import { NzModalModule } from 'ng-zorro-antd/modal';

@Component({
  selector: 'app-drawer',
  imports: [NgTemplateOutlet, NzDrawerModule],
  template: `
    <nz-drawer
      [nzBodyStyle]="bodyStyle()"
      [nzClosable]="closable()"
      [nzKeyboard]="keyboard()"
      [nzMaskClosable]="maskClosable()"
      [nzPlacement]="placement()"
      [nzTitle]="title()"
      [nzVisible]="visible()"
      [nzWidth]="width()"
      (nzOnClose)="closed.emit()"
    >
      <ng-container *nzDrawerContent>
        <ng-container [ngTemplateOutlet]="content ?? null" />
      </ng-container>
    </nz-drawer>
  `,
})
export class Drawer {
  readonly bodyStyle = input<object>({});
  readonly closable = input(true, { transform: booleanAttribute });
  readonly keyboard = input(true, { transform: booleanAttribute });
  readonly maskClosable = input(true, { transform: booleanAttribute });
  readonly placement = input<'top' | 'right' | 'bottom' | 'left'>('right');
  readonly title = input<string>();
  readonly visible = input(false, { transform: booleanAttribute });
  readonly width = input<number | string>(256);
  @ContentChild(TemplateRef) protected content?: TemplateRef<unknown>;

  readonly closed = output();
}

@Component({
  selector: 'app-modal',
  imports: [NgTemplateOutlet, NzModalModule],
  template: `
    <nz-modal
      [nzCancelText]="cancelText()"
      [nzCentered]="centered()"
      [nzClosable]="closable()"
      [nzFooter]="footer()"
      [nzKeyboard]="keyboard()"
      [nzMaskClosable]="maskClosable()"
      [nzOkDanger]="okDanger()"
      [nzOkDisabled]="okDisabled()"
      [nzOkLoading]="okLoading()"
      [nzOkText]="okText()"
      [nzTitle]="title()"
      [nzVisible]="visible()"
      [nzWidth]="width()"
      (nzOnCancel)="cancelled.emit()"
      (nzOnOk)="confirmed.emit()"
    >
      <ng-container *nzModalContent>
        <ng-container [ngTemplateOutlet]="content ?? null" />
      </ng-container>
    </nz-modal>
  `,
})
export class Modal {
  readonly cancelText = input<string>();
  readonly centered = input(false, { transform: booleanAttribute });
  readonly closable = input(true, { transform: booleanAttribute });
  readonly footer = input<string | TemplateRef<object> | null>();
  readonly keyboard = input(true, { transform: booleanAttribute });
  readonly maskClosable = input(true, { transform: booleanAttribute });
  readonly okDanger = input(false, { transform: booleanAttribute });
  readonly okDisabled = input(false, { transform: booleanAttribute });
  readonly okLoading = input(false, { transform: booleanAttribute });
  readonly okText = input<string>();
  readonly title = input<string>();
  readonly visible = input(false, { transform: booleanAttribute });
  readonly width = input<number | string>(520);
  @ContentChild(TemplateRef) protected content?: TemplateRef<unknown>;

  readonly cancelled = output();
  readonly confirmed = output();
}
