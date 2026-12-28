import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { Switch } from './switch';

@Component({
  imports: [Switch],
  template: `<app-switch [checked]="checked()" [disabled]="disabled()" (checkedChange)="checked.set($event)"
    >Active</app-switch
  >`,
})
class Host {
  readonly checked = signal(true);
  readonly disabled = signal(false);
}
describe('Switch', () => {
  it('keeps the accessible label, Boolean state and disabled semantics', () => {
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    const native = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('button[role=switch]');
    if (!native) throw new Error('Missing toggle button');
    expect(native.type).toBe('button');
    expect(native.textContent?.trim()).toBe('Active');
    expect(native.getAttribute('aria-checked')).toBe('true');
    native.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.checked()).toBe(false);
    expect(native.getAttribute('aria-checked')).toBe('false');
    fixture.componentInstance.disabled.set(true);
    fixture.detectChanges();
    expect(native.disabled).toBe(true);
    native.click();
    expect(fixture.componentInstance.checked()).toBe(false);
  });
});
