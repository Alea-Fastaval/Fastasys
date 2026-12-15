import { NgTemplateOutlet } from '@angular/common';
import { Component, input, TemplateRef } from '@angular/core';
import { NzTabComponent, NzTabDirective, NzTabsComponent } from 'ng-zorro-antd/tabs';

interface Tab {
  readonly title: string;
  readonly content: TemplateRef<unknown>;
}

@Component({
  selector: 'app-tabs',
  imports: [NgTemplateOutlet, NzTabComponent, NzTabDirective, NzTabsComponent],
  styles: `
    :host {
      display: block;
      min-inline-size: 0;
    }
  `,
  template: `
    <nz-tabs [nzAnimated]="false" [nzCanDeactivate]="canDeactivate">
      @for (tab of tabs(); track tab.content) {
        <nz-tab [nzTitle]="tab.title">
          <ng-template nz-tab>
            <ng-container [ngTemplateOutlet]="tab.content" />
          </ng-template>
        </nz-tab>
      }
    </nz-tabs>
  `,
})
export class Tabs {
  readonly tabs = input.required<readonly Tab[]>();
  readonly locked = input(false);

  protected readonly canDeactivate = (): boolean => !this.locked();
}
