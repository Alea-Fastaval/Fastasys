import '@angular/compiler';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { OverlayContainer } from '@angular/cdk/overlay';
import { TestbedHarnessEnvironment } from '@angular/cdk/testing/testbed';
import { MatMenuHarness } from '@angular/material/menu/testing';
import { Toolbar } from './toolbar';
import { describe, beforeEach, afterEach, it, expect, vi } from 'vitest';

describe('Toolbar Component', () => {
  let component: Toolbar;
  let fixture: ComponentFixture<Toolbar>;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Toolbar],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: 'participants', children: [] },
          { path: 'resources/rooms', children: [] },
        ]),
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(Toolbar);
    component = fixture.componentInstance;
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    vi.unstubAllGlobals();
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
    expect(component.isGroupActive(['/resources'])).toBe(false);
    expect(component.isGroupActive(['/management', '/user-management'])).toBe(false);
  });

  it('switches to a compact menu when the full toolbar no longer fits', async () => {
    let resize: (() => void) | undefined;
    const observed = new Set<HTMLElement>();
    vi.stubGlobal(
      'ResizeObserver',
      class {
        constructor(callback: () => void) {
          resize = callback;
        }

        public observe(element: HTMLElement): void {
          observed.add(element);
        }

        public disconnect(): void {
          observed.clear();
        }
      },
    );
    component.authService.currentUser.set({
      id: 1,
      username: 'admin',
      firstName: 'Admin',
      lastName: 'User',
      email: '',
      roles: [],
      privileges: ['participant_view'],
    });
    component.authService.isAuthenticated.set(true);
    handleInit();

    const toolbar: HTMLElement = fixture.nativeElement.querySelector('.main-toolbar');
    const nav = toolbar.querySelector('.nav-links');
    const search = toolbar.querySelector('app-participant-quick-search');
    expect(search).toBeTruthy();
    let width = 1400;
    let navWidth = 850;
    Object.defineProperty(toolbar, 'clientWidth', { get: () => width });
    for (const element of observed) {
      vi.spyOn(element, 'getBoundingClientRect').mockImplementation(
        () => new DOMRect(0, 0, element === nav ? navWidth : 80, 48),
      );
    }
    if (!resize) throw new Error('Expected the toolbar resize observer');

    resize();
    fixture.detectChanges();
    expect(toolbar.querySelector('.mobile-menu-trigger')).toBeNull();

    // Translated labels can make the desktop navigation wider without a viewport resize.
    navWidth = 1150;
    resize();
    fixture.detectChanges();
    expect(nav?.hasAttribute('inert')).toBe(true);
    expect(toolbar.querySelector('app-participant-quick-search')).toBe(search);
    expect(toolbar.querySelector('.account-trigger')?.textContent?.trim()).toBe('AU');
    expect(toolbar.querySelector('.brand')?.getAttribute('href')).toBe('/');

    const loader = TestbedHarnessEnvironment.loader(fixture);
    const menu = await loader.getHarness(MatMenuHarness.with({ selector: '.mobile-menu-trigger' }));
    await menu.open();
    const items = await menu.getItems();
    const itemText = await Promise.all(items.map(item => item.getText()));
    expect(itemText.slice(-2)).toEqual([
      expect.stringContaining('nav.language'),
      expect.stringContaining('nav.logout'),
    ]);

    await menu.clickItem({ text: /nav\.resources/ }, { text: /nav\.rooms/ });
    expect(TestBed.inject(Router).url).toBe('/resources/rooms');
    expect(await menu.isOpen()).toBe(false);

    width = 1800;
    resize();
    fixture.detectChanges();
    expect(toolbar.querySelector('.mobile-menu-trigger')).toBeNull();
    expect(nav?.hasAttribute('inert')).toBe(false);
    expect(toolbar.querySelector('app-participant-quick-search')).toBe(search);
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
