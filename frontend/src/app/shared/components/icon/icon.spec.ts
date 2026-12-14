import { TestBed } from '@angular/core/testing';
import { assert, expect, it } from 'vitest';
import { Icon } from './icon';

it('renders registered icons and updates when the type or theme changes', async () => {
  const fixture = TestBed.createComponent(Icon);
  const icon = fixture.nativeElement as HTMLElement;
  fixture.componentRef.setInput('type', 'phosphor:dice-five-bold');
  fixture.detectChanges();
  await fixture.whenStable();
  expect(icon.querySelector('svg')?.getAttribute('data-icon')).toBe('phosphor:dice-five-bold');

  fixture.componentRef.setInput('type', 'check-circle');
  fixture.detectChanges();
  await fixture.whenStable();
  const filledDrawing = icon.querySelector('svg path')?.getAttribute('d');
  assert(filledDrawing);
  expect(icon.querySelector('svg')?.getAttribute('data-icon')).toBe('check-circle');

  fixture.componentRef.setInput('theme', 'outline');
  fixture.detectChanges();
  await fixture.whenStable();
  const outlineDrawing = icon.querySelector('svg path')?.getAttribute('d');
  assert(outlineDrawing);
  expect(outlineDrawing).not.toBe(filledDrawing);
});

it('is decorative by default and exposes a single image label when provided', async () => {
  const fixture = TestBed.createComponent(Icon);
  const icon = fixture.nativeElement as HTMLElement;
  fixture.componentRef.setInput('type', 'plus');
  fixture.componentRef.setInput('theme', 'outline');
  fixture.detectChanges();
  await fixture.whenStable();
  expect(icon.getAttribute('aria-hidden')).toBe('true');
  expect(icon.getAttribute('role')).toBeNull();

  fixture.componentRef.setInput('ariaLabel', 'Add area');
  fixture.detectChanges();
  expect(icon.getAttribute('aria-hidden')).toBeNull();
  expect(icon.getAttribute('role')).toBe('img');
  expect(icon.getAttribute('aria-label')).toBe('Add area');
  expect(icon.querySelector('span')?.getAttribute('aria-hidden')).toBe('true');
});
