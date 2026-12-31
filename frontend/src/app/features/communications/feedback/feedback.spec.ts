import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import '@angular/compiler';
import { TestBed } from '@angular/core/testing';
import { assert, beforeEach, expect, it } from 'vitest';
import { FeedbackComponent } from './feedback';

beforeEach(async () => {
  await TestBed.configureTestingModule({
    imports: [FeedbackComponent],
    providers: [provideHttpClient(), provideHttpClientTesting()],
  }).compileComponents();
});

it('supports multiple categories and retains failed feedback until delivery succeeds', async () => {
  const fixture = TestBed.createComponent(FeedbackComponent);
  const component = fixture.componentInstance;
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();
  http.expectOne('/assets/i18n/en.json').flush({});
  const page: HTMLElement = fixture.nativeElement;
  const submit = page.querySelector<HTMLButtonElement>('button[type="submit"]');
  assert(submit);
  expect(submit.disabled).toBe(true);
  expect(page.querySelector('input[name="name"]')).toBeNull();
  component.message.set(' ');
  await fixture.whenStable();
  expect(submit.disabled).toBe(true);
  component.message.set('x');
  await fixture.whenStable();
  expect(submit.disabled).toBe(false);
  component.message.set('  Please improve search.  ');
  component.toggle('feature', true);
  component.toggle('bug', true);
  await fixture.whenStable();
  expect(submit.disabled).toBe(false);

  submit.click();
  component.send();
  const request = http.expectOne({ method: 'POST', url: '/api/feedback' });
  expect(request.request.body).toEqual({
    message: 'Please improve search.',
    categories: ['feature', 'bug'],
  });
  request.flush({}, { status: 503, statusText: 'Unavailable' });
  await fixture.whenStable();
  expect(component.message()).toContain('Please improve search.');
  expect(component.selected()).toEqual(['feature', 'bug']);
  expect(page.querySelector('[role="alert"]')?.textContent).toContain('feedback.unavailable');
  expect(component.sent()).toBe(false);

  submit.click();
  const retry = http.expectOne({ method: 'POST', url: '/api/feedback' });
  expect(retry.request.body).toEqual({ message: 'Please improve search.', categories: ['feature', 'bug'] });
  retry.flush(null, { status: 204, statusText: 'No Content' });
  await fixture.whenStable();
  expect(component.message()).toBe('');
  expect(component.selected()).toEqual([]);
  expect(submit.disabled).toBe(true);
  expect(page.querySelector('[role="status"]')?.textContent).toContain('feedback.sent');
  http.verify();
});
