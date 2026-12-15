import { Directive, ElementRef, inject, input, signal } from '@angular/core';

interface MapPanDrag {
  readonly id: number;
  readonly x: number;
  readonly y: number;
  readonly left: number;
  readonly top: number;
}

@Directive({
  selector: '[appRoomMapPan]',
  host: {
    '[class.can-pan]': 'panEnabled()',
    '[class.is-panning]': 'panning()',
    '(pointerdown)': 'start($event)',
    '(pointermove)': 'move($event)',
    '(pointerup)': 'finish($event)',
    '(pointercancel)': 'finish($event)',
    '(lostpointercapture)': 'finish($event)',
    '(pointerleave)': 'leave($event)',
  },
})
export class RoomMapPan {
  private readonly viewport = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  readonly panEnabled = input(false);
  protected readonly panning = signal(false);
  private drag: MapPanDrag | null = null;

  protected start(event: PointerEvent): void {
    const target = event.target;
    if (
      !this.panEnabled() ||
      this.drag ||
      event.pointerType !== 'mouse' ||
      !event.isPrimary ||
      event.button !== 0 ||
      !(target instanceof HTMLElement) ||
      !target.hasAttribute('data-room-map-pan-surface') ||
      (this.viewport.scrollWidth <= this.viewport.clientWidth &&
        this.viewport.scrollHeight <= this.viewport.clientHeight)
    )
      return;

    this.drag = {
      id: event.pointerId,
      x: event.clientX,
      y: event.clientY,
      left: this.viewport.scrollLeft,
      top: this.viewport.scrollTop,
    };
  }

  protected move(event: PointerEvent): void {
    const drag = this.drag;
    if (!drag || drag.id !== event.pointerId) return;
    if (!this.panEnabled() || !(event.buttons & 1)) {
      this.finish(event);
      return;
    }

    const dx = event.clientX - drag.x;
    const dy = event.clientY - drag.y;
    if (!this.panning()) {
      if (Math.hypot(dx, dy) < 5) return;
      this.viewport.setPointerCapture(event.pointerId);
      this.panning.set(true);
    }
    event.preventDefault();
    this.viewport.scrollLeft = drag.left - dx;
    this.viewport.scrollTop = drag.top - dy;
  }

  protected finish(event: PointerEvent): void {
    if (this.drag?.id !== event.pointerId) return;
    this.drag = null;
    this.panning.set(false);
    if (this.viewport.hasPointerCapture(event.pointerId)) this.viewport.releasePointerCapture(event.pointerId);
  }

  protected leave(event: PointerEvent): void {
    if (!this.panning()) this.finish(event);
  }
}
