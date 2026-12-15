import { AriaDescriber } from '@angular/cdk/a11y';
import { DOCUMENT } from '@angular/common';
import {
  DestroyRef,
  Directive,
  ElementRef,
  Renderer2,
  ViewContainerRef,
  booleanAttribute,
  effect,
  inject,
  input,
} from '@angular/core';
import { NzTooltipComponent } from 'ng-zorro-antd/tooltip';

/** Shared, text-only tooltip. Create the overlay lazily so tables can use it on every action. */
@Directive({
  selector: '[appTooltip]',
  host: {
    '(pointerenter)': 'enter($event)',
    '(pointerleave)': 'leave()',
    '(focusin)': 'focus()',
    '(focusout)': 'blur($event)',
  },
})
export class Tooltip {
  readonly text = input<string | null | undefined>(null, { alias: 'appTooltip' });
  readonly tooltipOnlyWhenClipped = input(false, { transform: booleanAttribute });

  private readonly trigger = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly view = inject(ViewContainerRef);
  private readonly renderer = inject(Renderer2);
  private readonly document = inject(DOCUMENT);
  private readonly describer = inject(AriaDescriber);
  private overlay?: NzTooltipComponent;
  private clearListeners: (() => void)[] = [];
  private timer?: ReturnType<typeof setTimeout>;
  private hovering = false;
  private hoveringOverlay = false;
  private focused = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      clearTimeout(this.timer);
      this.removeListeners();
    });
    effect(onCleanup => {
      const text = this.text();
      const clipped = this.tooltipOnlyWhenClipped();
      if (this.overlay?.nzVisible) {
        if (!text || !this.canShow()) this.hide();
        else {
          this.overlay.nzTitle = text;
          this.overlay.updateByDirective();
        }
      }
      const node = this.trigger.nativeElement;
      // Clipped text already remains available to screen readers in the trigger.
      if (text && !clipped && node.getAttribute('aria-label') !== text) {
        this.describer.describe(node, text, 'tooltip');
        onCleanup(() => this.describer.removeDescription(node, text, 'tooltip'));
      }
    });
  }

  protected enter(event: PointerEvent): void {
    if (event.pointerType === 'touch') return;
    this.hovering = true;
    clearTimeout(this.timer);
    if (this.canShow()) this.timer = setTimeout(() => this.show(), 150);
  }

  protected leave(): void {
    this.hovering = false;
    this.maybeHide();
  }

  protected focus(): void {
    // Mouse focus on a button should not pin a transient tooltip open.
    if (!this.trigger.nativeElement.matches(':focus-visible')) return;
    this.focused = true;
    clearTimeout(this.timer);
    this.show();
  }

  protected blur(event: FocusEvent): void {
    if (event.relatedTarget instanceof Node && this.trigger.nativeElement.contains(event.relatedTarget)) return;
    this.focused = false;
    this.maybeHide();
  }

  private canShow(): boolean {
    const node = this.trigger.nativeElement;
    return (
      !!this.text()?.trim() &&
      (!this.tooltipOnlyWhenClipped() || node.scrollHeight > node.clientHeight || node.scrollWidth > node.clientWidth)
    );
  }

  private show(): void {
    const text = this.text();
    if (!text || !this.canShow() || this.overlay?.nzVisible) return;
    this.removeListeners();
    if (!this.overlay) {
      const ref = this.view.createComponent(NzTooltipComponent);
      this.overlay = ref.instance;
      const shell = ref.location.nativeElement as HTMLElement;
      // Like the wrapped Zorro directive, keep the overlay host out of the layout.
      this.renderer.removeChild(this.renderer.parentNode(shell), shell);
      this.overlay.setOverlayOrigin(this.trigger);
      this.overlay.nzTrigger = null;
      this.overlay.nzPlacement = ['top'];
      this.overlay.nzOverlayClassName = 'fs-tooltip';
    }
    const overlay = this.overlay;
    overlay.nzTitle = text;
    overlay.updateByDirective();
    overlay.show();

    const pane = overlay.overlay?.overlayRef?.overlayElement;
    if (pane) {
      this.clearListeners.push(
        this.renderer.listen(pane, 'pointerenter', () => {
          this.hoveringOverlay = true;
          clearTimeout(this.timer);
        }),
        this.renderer.listen(pane, 'pointerleave', () => {
          this.hoveringOverlay = false;
          this.maybeHide();
        }),
      );
    }
    this.clearListeners.push(
      this.renderer.listen(
        this.document,
        'keydown',
        (event: KeyboardEvent) => {
          if (event.key === 'Escape' && overlay.nzVisible) {
            this.hide();
            event.stopPropagation();
          }
        },
        { capture: true },
      ),
    );
  }

  private maybeHide(): void {
    clearTimeout(this.timer);
    if (!this.hovering && !this.hoveringOverlay && !this.focused) {
      this.timer = setTimeout(() => this.hide(), 150);
    }
  }

  private hide(): void {
    clearTimeout(this.timer);
    this.hoveringOverlay = false;
    this.removeListeners();
    this.overlay?.hide();
  }

  private removeListeners(): void {
    for (const dispose of this.clearListeners) dispose();
    this.clearListeners = [];
  }
}
