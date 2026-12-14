import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { expect, it } from 'vitest';
import { Icon } from './icon';

@Component({
  imports: [Icon],
  template: `
    <app-icon type="dashboard" />
    <app-icon [type]="glyph()" [ariaLabel]="label()" />
  `,
})
class Host {
  readonly glyph = signal('phosphor:dice-five-bold');
  readonly label = signal<string | undefined>(undefined);
}

it('renders a literal icon type and updates a type bound to reactive data', async () => {
  const fixture = TestBed.createComponent(Host);
  fixture.detectChanges();
  await fixture.whenStable();
  const host = fixture.nativeElement as HTMLElement;
  const [literal, dynamic] = host.querySelectorAll('app-icon');
  expect(literal.querySelector('svg')?.getAttribute('data-icon')).toBe('dashboard');
  expect(dynamic.querySelector('svg')?.getAttribute('data-icon')).toBe('phosphor:dice-five-bold');

  fixture.componentInstance.glyph.set('check-circle');
  fixture.detectChanges();
  await fixture.whenStable();
  expect(dynamic.querySelector('svg')?.getAttribute('data-icon')).toBe('check-circle');
});

it('hides a decorative icon and exposes one named image only while it has a label', async () => {
  const fixture = TestBed.createComponent(Host);
  fixture.detectChanges();
  await fixture.whenStable();
  const icon = (fixture.nativeElement as HTMLElement).querySelectorAll('app-icon')[1];
  expect(icon.getAttribute('aria-hidden')).toBe('true');
  expect(icon.hasAttribute('role')).toBe(false);

  fixture.componentInstance.label.set('Add area');
  fixture.detectChanges();
  expect(icon.getAttribute('aria-hidden')).toBeNull();
  expect(icon.getAttribute('role')).toBe('img');
  expect(icon.getAttribute('aria-label')).toBe('Add area');
  expect(icon.querySelector('span')?.getAttribute('aria-hidden')).toBe('true');

  fixture.componentInstance.label.set(undefined);
  fixture.detectChanges();
  expect(icon.getAttribute('aria-hidden')).toBe('true');
  expect(icon.hasAttribute('role')).toBe(false);
  expect(icon.hasAttribute('aria-label')).toBe(false);
});
