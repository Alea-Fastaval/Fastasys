import '@angular/compiler';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { OverlayContainer } from '@angular/cdk/overlay';
import { Toolbar } from './toolbar';
import { describe, beforeEach, afterEach, it, expect } from 'vitest';

describe('Toolbar Component', () => {
  let component: Toolbar;
  let fixture: ComponentFixture<Toolbar>;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Toolbar],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();

    fixture = TestBed.createComponent(Toolbar);
    component = fixture.componentInstance;
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  const handleInit = () => {
    fixture.detectChanges();
    httpMock.expectOne('/assets/i18n/en.json').flush({});
  };

  it('should create toolbar component', () => {
    handleInit();
    expect(component).toBeTruthy();
  });

  it('should check active route states', () => {
    handleInit();
    expect(component.isResourcesActive()).toBe(false);
    expect(component.isManagementActive()).toBe(false);
  });

  it.each([
    { firstName: 'Admin', lastName: 'User', expected: 'Admin User', initials: 'AU' },
    { firstName: '', lastName: '', expected: 'ada', initials: 'AD' },
  ])(
    'shows the account menu for $expected between the language selector and logout',
    async ({ firstName, lastName, expected, initials }) => {
      handleInit();
      const toolbar: HTMLElement = fixture.nativeElement;
      expect(toolbar.querySelector('.account-trigger')).toBeNull();

      component.authService.currentUser.set({
        id: 1,
        username: 'ada',
        email: 'ada@example.com',
        firstName,
        lastName,
        roles: [],
        privileges: [],
      });
      component.authService.isAuthenticated.set(true);
      fixture.detectChanges();

      const trigger = toolbar.querySelector<HTMLButtonElement>('.account-trigger');
      if (!trigger) throw new Error('Expected the account menu trigger');
      expect(trigger.textContent?.trim()).toBe(initials);
      expect(trigger.previousElementSibling?.querySelector('.lang-switcher-btn')).not.toBeNull();
      const logout = Array.from(toolbar.querySelectorAll('button')).find(
        button => button.querySelector('mat-icon')?.textContent?.trim() === 'logout',
      );
      expect(logout && trigger.compareDocumentPosition(logout)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);

      trigger.click();
      fixture.detectChanges();
      await fixture.whenStable();
      const panel = TestBed.inject(OverlayContainer).getContainerElement();
      expect(panel.querySelector('.account-details strong')?.textContent?.trim()).toBe(expected);
      expect(panel.querySelector('.account-details span')?.textContent?.trim()).toBe('ada@example.com');
      expect(panel.querySelector('a')?.getAttribute('href')).toBe('/profile');

      component.authService.logout();
      fixture.detectChanges();
      expect(toolbar.querySelector('.account-trigger')).toBeNull();
    },
  );
});
