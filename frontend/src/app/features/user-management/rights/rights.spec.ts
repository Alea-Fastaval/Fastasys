import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { describe, beforeEach, afterEach, it, expect } from 'vitest';
import { RightsComponent } from './rights';

describe('Rights catalog', () => {
  let fixture: ComponentFixture<RightsComponent>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [RightsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    fixture = TestBed.createComponent(RightsComponent);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('displays and searches the actual catalog, including keys without edit/view suffixes', () => {
    fixture.detectChanges();
    http.expectOne('/assets/i18n/en.json').flush({});
    http.expectOne({ method: 'GET', url: '/api/users/privileges' }).flush([
      { id: 1, name: 'Check in Participant', key: 'checkin_edit' },
      { id: 2, name: 'Edit Email Templates', key: 'email_template_edit' },
      { id: 3, name: 'Custom system capability', key: 'new_system_capability' },
    ]);
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelectorAll('.catalog-right')).toHaveLength(3);
    expect(host.querySelector('.catalog-right code')).toBeNull();
    expect(host.textContent).not.toContain('email_template_edit');
    expect(host.querySelector('input[type="checkbox"], button[type="submit"]')).toBeNull();
    const search = host.querySelector<HTMLInputElement>('#access-catalog-search');
    if (!search) throw Error('Missing catalog search field');
    search.value = 'new_system';
    search.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
    expect(host.querySelectorAll('.catalog-right')).toHaveLength(1);
    expect(host.querySelector('.catalog-right')?.textContent).toContain('Custom system capability');
    expect(host.querySelector('a[href="/user-management/roles"]')).not.toBeNull();
  });
});
