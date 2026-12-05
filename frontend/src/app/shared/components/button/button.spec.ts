import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { assert, expect, it } from 'vitest';
import { Button } from './button';

@Component({
  imports: [Button],
  template: `
    <form (submit)="$event.preventDefault(); submissions = submissions + 1">
      <app-button appearance="primary" type="submit" [disabled]="disabled()">Save</app-button>
    </form>
    <app-button appearance="quiet" [route]="['/participants', 7]">Participant</app-button>
    <app-button href="/id-cards?ids=7" target="_blank" label="Print" icon="phosphor:fork-knife-fill" />
  `,
})
class ButtonHost {
  readonly disabled = signal(false);
  submissions = 0;
}

it('submits the enclosing form and respects the disabled state', () => {
  TestBed.configureTestingModule({ providers: [provideRouter([])] });
  const fixture = TestBed.createComponent(ButtonHost);
  fixture.detectChanges();
  const root = fixture.nativeElement as HTMLElement;
  const submit = root.querySelector('button');
  assert(submit);
  expect(submit.classList.contains('ant-btn-primary')).toBe(true);
  expect(submit.textContent?.trim()).toBe('Save');

  submit.click();
  expect(fixture.componentInstance.submissions).toBe(1);
  fixture.componentInstance.disabled.set(true);
  fixture.detectChanges();
  expect(submit.disabled).toBe(true);
  submit.click();
  expect(fixture.componentInstance.submissions).toBe(1);
});

it('renders anchors for Angular routes and explicit URLs', async () => {
  TestBed.configureTestingModule({
    providers: [provideRouter([{ path: 'participants/:id', component: Button }])],
  });
  const fixture = TestBed.createComponent(ButtonHost);
  fixture.detectChanges();
  const root = fixture.nativeElement as HTMLElement;
  const [route, url] = root.querySelectorAll('a');
  expect(route.classList.contains('ant-btn-text')).toBe(true);
  expect(route.getAttribute('href')).toBe('/participants/7');
  expect(url.getAttribute('href')).toBe('/id-cards?ids=7');
  expect(url.target).toBe('_blank');
  expect(url.rel).toBe('noopener');
  expect(url.textContent?.trim()).toBe('Print');
  await fixture.whenStable();
  expect(url.querySelector('svg')?.getAttribute('viewBox')).toBe('0 0 256 256');

  route.click();
  await fixture.whenStable();
  expect(TestBed.inject(Router).url).toBe('/participants/7');
});
