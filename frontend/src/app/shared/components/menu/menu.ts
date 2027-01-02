import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  ElementRef,
  Injector,
  OnChanges,
  SimpleChanges,
  ViewEncapsulation,
  afterNextRender,
  booleanAttribute,
  inject,
  signal,
  input,
  output,
} from '@angular/core';
import { Params, RouterLink } from '@angular/router';
import { Icon } from '../icon/icon';
import { Button } from '../button/button';
import { NzMenuModule } from 'ng-zorro-antd/menu';

interface MenuEntry {
  key: string;
  label: string;
  icon?: string;
  selected?: boolean;
  warningLabel?: string;
  status?: { tone: 'live' | 'muted' | 'stale'; label: string; description: string };
}

export interface MenuLink extends MenuEntry {
  dividerBefore?: boolean;
  route?: string;
  queryParams?: Params;
  buttonSubtitle?: string;
  buttonAriaLabel?: string;
}

export interface MenuGroup extends MenuEntry {
  children: readonly MenuLink[];
}

@Component({
  selector: 'app-menu',
  imports: [NgTemplateOutlet, Icon, Button, NzMenuModule, RouterLink],
  templateUrl: './menu.html',
  styleUrl: './menu.scss',
  encapsulation: ViewEncapsulation.None,
})
export class Menu implements OnChanges {
  readonly items = input.required<readonly (MenuLink | MenuGroup)[]>();
  readonly collapsed = input(false, { transform: booleanAttribute });
  readonly bottomAlignedKey = input<string>();
  readonly navigated = output();

  readonly openGroup = signal<string | null>(null);
  private readonly injector = inject(Injector);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private activeGroup: string | null = null;

  ngOnChanges(changes: SimpleChanges): void {
    const nextGroup = this.items().find(item => 'children' in item && item.selected)?.key ?? null;
    if (changes['collapsed'] || this.activeGroup !== nextGroup) {
      this.openGroup.set(this.collapsed() ? null : nextGroup);
    }
    this.activeGroup = nextGroup;
  }

  public onGroupOpen(key: string, open: boolean): void {
    if (open) this.openGroup.set(key);
    else if (this.openGroup() === key) this.openGroup.set(null);
  }

  public showGroup(event: Event, key: string, links: HTMLElement): void {
    event.preventDefault();
    this.openGroup.set(key);
    afterNextRender(() => links.querySelector<HTMLElement>('a[href]')?.focus(), { injector: this.injector });
  }

  public closeGroup(event: Event, key: string): void {
    if (this.openGroup() !== key) return;
    event.preventDefault();
    event.stopPropagation();
    this.openGroup.set(null);
    Array.from(this.element.nativeElement.querySelectorAll<HTMLButtonElement>('.fs-menu-trigger'))
      .find(button => button.dataset['menuKey'] === key)
      ?.focus();
  }

  public moveWithinGroup(event: Event, links: HTMLElement, direction: number): void {
    const available = Array.from(links.querySelectorAll<HTMLAnchorElement>('a[href]'));
    if (!available.length) return;
    event.preventDefault();
    const index = available.indexOf(event.target as HTMLAnchorElement);
    available[(index + direction + available.length) % available.length]?.focus();
  }
}
