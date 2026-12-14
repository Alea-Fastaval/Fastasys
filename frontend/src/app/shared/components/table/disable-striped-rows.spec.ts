import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { expect, it } from 'vitest';
import { DisableStripedRows } from './disable-striped-rows';

@Component({
  imports: [DisableStripedRows],
  template: `
    <table [disableStripedRows]="disabled()"></table>
    <table disableStripedRows="false"></table>
  `,
})
class PlainTableHost {
  readonly disabled = signal(false);
}

it('leaves native tables striped unless the opt-out input is true', () => {
  const fixture = TestBed.createComponent(PlainTableHost);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const [toggle, defaultStriping] = element.querySelectorAll('table');
  expect(toggle.classList.contains('fs-table-unstriped')).toBe(false);
  expect(defaultStriping.classList.contains('fs-table-unstriped')).toBe(false);

  fixture.componentInstance.disabled.set(true);
  fixture.detectChanges();
  expect(toggle.classList.contains('fs-table-unstriped')).toBe(true);
  expect(defaultStriping.classList.contains('fs-table-unstriped')).toBe(false);

  fixture.componentInstance.disabled.set(false);
  fixture.detectChanges();
  expect(toggle.classList.contains('fs-table-unstriped')).toBe(false);
});
