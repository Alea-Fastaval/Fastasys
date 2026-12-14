import { NgTemplateOutlet } from '@angular/common';
import { Component, ContentChild, EventEmitter, Input, Output, TemplateRef, booleanAttribute } from '@angular/core';
import { NzDrawerModule } from 'ng-zorro-antd/drawer';
import { NzModalModule } from 'ng-zorro-antd/modal';

@Component({
  selector: 'app-drawer',
  imports: [NgTemplateOutlet, NzDrawerModule],
  template: `
    <nz-drawer
      [nzBodyStyle]="bodyStyle"
      [nzClosable]="closable"
      [nzKeyboard]="keyboard"
      [nzMaskClosable]="maskClosable"
      [nzPlacement]="placement"
      [nzTitle]="title"
      [nzVisible]="visible"
      [nzWidth]="width"
      (nzOnClose)="closed.emit()"
    >
      <ng-container *nzDrawerContent>
        <ng-container [ngTemplateOutlet]="content ?? null" />
      </ng-container>
    </nz-drawer>
  `,
})
export class Drawer {
  @Input() bodyStyle: object = {};
  @Input({ transform: booleanAttribute }) closable = true;
  @Input({ transform: booleanAttribute }) keyboard = true;
  @Input({ transform: booleanAttribute }) maskClosable = true;
  @Input() placement: 'top' | 'right' | 'bottom' | 'left' = 'right';
  @Input() title?: string;
  @Input({ transform: booleanAttribute }) visible = false;
  @Input() width: number | string = 256;
  @ContentChild(TemplateRef) protected content?: TemplateRef<unknown>;

  @Output() readonly closed = new EventEmitter<void>();
}

@Component({
  selector: 'app-modal',
  imports: [NgTemplateOutlet, NzModalModule],
  template: `
    <nz-modal
      [nzCancelText]="cancelText"
      [nzCentered]="centered"
      [nzClosable]="closable"
      [nzFooter]="footer"
      [nzKeyboard]="keyboard"
      [nzMaskClosable]="maskClosable"
      [nzOkDanger]="okDanger"
      [nzOkDisabled]="okDisabled"
      [nzOkLoading]="okLoading"
      [nzOkText]="okText"
      [nzTitle]="title"
      [nzVisible]="visible"
      [nzWidth]="width"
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
  @Input() cancelText?: string;
  @Input({ transform: booleanAttribute }) centered = false;
  @Input({ transform: booleanAttribute }) closable = true;
  @Input() footer?: string | TemplateRef<object> | null;
  @Input({ transform: booleanAttribute }) keyboard = true;
  @Input({ transform: booleanAttribute }) maskClosable = true;
  @Input({ transform: booleanAttribute }) okDanger = false;
  @Input({ transform: booleanAttribute }) okDisabled = false;
  @Input({ transform: booleanAttribute }) okLoading = false;
  @Input() okText?: string;
  @Input() title?: string;
  @Input({ transform: booleanAttribute }) visible = false;
  @Input() width: number | string = 520;
  @ContentChild(TemplateRef) protected content?: TemplateRef<unknown>;

  @Output() readonly cancelled = new EventEmitter<void>();
  @Output() readonly confirmed = new EventEmitter<void>();
}
