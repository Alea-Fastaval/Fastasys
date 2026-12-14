import { ChangeDetectorRef, Directive, Input, OnChanges, SimpleChanges, booleanAttribute, inject } from '@angular/core';
import { NzDrawerComponent } from 'ng-zorro-antd/drawer';
import { NzModalComponent } from 'ng-zorro-antd/modal';
import { forwardInputChanges } from './apply-inputs';

@Directive({ selector: 'nz-drawer[appDrawer]' })
export class DrawerControls implements OnChanges {
  private readonly control = inject<NzDrawerComponent<object>>(NzDrawerComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() public set bodyStyle(value: NzDrawerComponent<object>['nzBodyStyle']) {
    this.control.nzBodyStyle = value;
  }
  @Input({ transform: booleanAttribute }) public set closable(value: NzDrawerComponent<object>['nzClosable']) {
    this.control.nzClosable = value;
  }
  @Input({ transform: booleanAttribute }) public set keyboard(value: NzDrawerComponent<object>['nzKeyboard']) {
    this.control.nzKeyboard = value;
  }
  @Input({ transform: booleanAttribute }) public set maskClosable(value: NzDrawerComponent<object>['nzMaskClosable']) {
    this.control.nzMaskClosable = value;
  }
  @Input() public set placement(value: NzDrawerComponent<object>['nzPlacement']) {
    this.control.nzPlacement = value;
  }
  @Input() public set title(value: NzDrawerComponent<object>['nzTitle']) {
    this.control.nzTitle = value;
  }
  @Input({ transform: booleanAttribute }) public set visible(value: NzDrawerComponent<object>['nzVisible']) {
    this.control.nzVisible = value;
  }
  @Input() public set width(value: NzDrawerComponent<object>['nzWidth']) {
    this.control.nzWidth = value;
  }

  ngOnChanges(changes: SimpleChanges): void {
    forwardInputChanges(
      changes,
      {
        bodyStyle: 'nzBodyStyle',
        closable: 'nzClosable',
        keyboard: 'nzKeyboard',
        maskClosable: 'nzMaskClosable',
        placement: 'nzPlacement',
        title: 'nzTitle',
        visible: 'nzVisible',
        width: 'nzWidth',
      },
      mapped => this.control.ngOnChanges(mapped),
    );
    this.cdr.markForCheck();
  }
}

@Directive({ selector: 'nz-modal[appModal]' })
export class ModalControls implements OnChanges {
  private readonly control = inject(NzModalComponent, { self: true });
  private readonly cdr = inject(ChangeDetectorRef);

  @Input() public set cancelText(value: NzModalComponent['nzCancelText']) {
    this.control.nzCancelText = value;
  }
  @Input({ transform: booleanAttribute }) public set centered(value: NzModalComponent['nzCentered']) {
    this.control.nzCentered = value;
  }
  @Input({ transform: booleanAttribute }) public set closable(value: NzModalComponent['nzClosable']) {
    this.control.nzClosable = value;
  }
  @Input() public set footer(value: NzModalComponent['nzFooter']) {
    this.control.nzFooter = value;
  }
  @Input({ transform: booleanAttribute }) public set keyboard(value: NzModalComponent['nzKeyboard']) {
    this.control.nzKeyboard = value;
  }
  @Input({ transform: booleanAttribute }) public set maskClosable(value: NzModalComponent['nzMaskClosable']) {
    this.control.nzMaskClosable = value;
  }
  @Input({ transform: booleanAttribute }) public set okDanger(value: NzModalComponent['nzOkDanger']) {
    this.control.nzOkDanger = value;
  }
  @Input({ transform: booleanAttribute }) public set okDisabled(value: NzModalComponent['nzOkDisabled']) {
    this.control.nzOkDisabled = value;
  }
  @Input({ transform: booleanAttribute }) public set okLoading(value: NzModalComponent['nzOkLoading']) {
    this.control.nzOkLoading = value;
  }
  @Input() public set okText(value: NzModalComponent['nzOkText']) {
    this.control.nzOkText = value;
  }
  @Input() public set title(value: NzModalComponent['nzTitle']) {
    this.control.nzTitle = value;
  }
  @Input({ transform: booleanAttribute }) public set visible(value: NzModalComponent['nzVisible']) {
    this.control.nzVisible = value;
  }
  @Input() public set width(value: NzModalComponent['nzWidth']) {
    this.control.nzWidth = value;
  }

  ngOnChanges(changes: SimpleChanges): void {
    forwardInputChanges(
      changes,
      {
        cancelText: 'nzCancelText',
        centered: 'nzCentered',
        closable: 'nzClosable',
        footer: 'nzFooter',
        keyboard: 'nzKeyboard',
        maskClosable: 'nzMaskClosable',
        okDanger: 'nzOkDanger',
        okDisabled: 'nzOkDisabled',
        okLoading: 'nzOkLoading',
        okText: 'nzOkText',
        title: 'nzTitle',
        visible: 'nzVisible',
        width: 'nzWidth',
      },
      mapped => this.control.ngOnChanges(mapped),
    );
    this.cdr.markForCheck();
  }
}
