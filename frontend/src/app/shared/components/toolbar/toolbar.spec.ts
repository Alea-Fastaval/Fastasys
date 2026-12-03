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
          { path: 'login', children: [] },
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
    const toolbar: HTMLElement = fixture.nativeElement;
    expect(toolbar.querySelector('.lang-switcher-btn')).not.toBeNull();
    expect(toolbar.querySelector('.account-trigger')).toBeNull();
    expect(toolbar.querySelector('.toolbar-search')).toBeNull();
  });

  it('should check active route states', () => {
    handleInit();
    expect(component.isGroupActive(['/resources/rooms'])).toBe(false);
    expect(component.isGroupActive(['/user-management'])).toBe(false);
  });

  it('keeps only the current desktop submenu open when moving across the toolbar', () => {
    component.authService.isAuthenticated.set(true);
    handleInit();
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });

    try {
      const toolbar: HTMLElement = fixture.nativeElement;
      const groups = Array.from(toolbar.querySelectorAll<HTMLElement>('.nav-links .menu-hover-wrapper'));
      const expandedGroups = () => groups.filter(group => group.querySelector('button[aria-expanded="true"]'));
      const [participants] = groups;
      participants.dispatchEvent(new MouseEvent('mouseenter'));
      fixture.detectChanges();
      expect(expandedGroups()).toEqual([participants]);

      const overlay = TestBed.inject(OverlayContainer).getContainerElement();
      const panelContent = overlay.querySelector('[role="menu"] .mat-mdc-menu-content > div');
      if (!panelContent) throw new Error('Expected the participant submenu');
      participants.dispatchEvent(new MouseEvent('mouseleave'));
      panelContent.dispatchEvent(new MouseEvent('mouseenter'));
      vi.advanceTimersByTime(150);
      fixture.detectChanges();
      expect(expandedGroups()).toEqual([participants]);

      panelContent.dispatchEvent(new MouseEvent('mouseleave'));
      let previous = participants;
      for (const group of [...groups].reverse()) {
        previous.dispatchEvent(new MouseEvent('mouseleave'));
        group.dispatchEvent(new MouseEvent('mouseenter'));
        fixture.detectChanges();
        expect(expandedGroups()).toEqual([group]);
        previous = group;
      }

      previous.dispatchEvent(new MouseEvent('mouseleave'));
      vi.advanceTimersByTime(150);
      fixture.detectChanges();
      expect(expandedGroups()).toEqual([]);
    } finally {
      vi.useRealTimers();
    }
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
    const search = toolbar.querySelector('.toolbar-search');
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
    navWidth = 1300;
    resize();
    fixture.detectChanges();
    expect(nav?.hasAttribute('inert')).toBe(true);
    expect(toolbar.querySelector('.toolbar-search')).toBe(search);
    expect(toolbar.querySelector('.account-trigger')?.textContent?.trim()).toBe('AU');
    expect(toolbar.querySelector('.brand')?.getAttribute('href')).toBe('/');

    const loader = TestbedHarnessEnvironment.loader(fixture);
    const menu = await loader.getHarness(MatMenuHarness.with({ selector: '.mobile-menu-trigger' }));
    await menu.open();
    const items = await menu.getItems();
    const itemText = await Promise.all(items.map(item => item.getText()));
    expect(itemText.join(' ')).not.toMatch(/nav\.(language|logout)/);

    await menu.clickItem({ text: /infosysNav\.rooms$/ }, { text: 'infosysNav.allRooms' });
    expect(TestBed.inject(Router).url).toBe('/resources/rooms');
    expect(await menu.isOpen()).toBe(false);

    width = 1800;
    resize();
    fixture.detectChanges();
    expect(toolbar.querySelector('.mobile-menu-trigger')).toBeNull();
    expect(nav?.hasAttribute('inert')).toBe(false);
    expect(toolbar.querySelector('.toolbar-search')).toBe(search);
  });

  it.each([false, true])('keeps unavailable pages disabled in the menu (compact=%s)', async compact => {
    component.authService.currentUser.set({
      id: 1,
      username: 'admin',
      firstName: 'Admin',
      lastName: 'User',
      email: '',
      roles: ['Admin'],
      privileges: [],
    });
    component.authService.isAuthenticated.set(true);
    component.compact.set(compact);
    handleInit();

    const loader = TestbedHarnessEnvironment.loader(fixture);
    const desktop = await loader.getAllHarnesses(MatMenuHarness.with({ selector: 'nav button' }));
    const mobile = await loader.getHarnessOrNull(MatMenuHarness.with({ selector: '.mobile-menu-trigger' }));
    let activities: MatMenuHarness | undefined;
    if (mobile) {
      await mobile.open();
      const [group] = await mobile.getItems({ text: /nav\.activities/ });
      activities = (await group.getSubmenu()) ?? undefined;
    } else {
      const labels = await Promise.all(desktop.map(menu => menu.getTriggerText()));
      activities = desktop[labels.findIndex(label => label.includes('nav.activities'))];
    }
    if (!activities) throw new Error('Expected the activity menu');
    await activities.open();

    for (const label of ['importExportActivities', 'roleplayingVoting', 'boardgameVoting', 'downloadBallots']) {
      const [item] = await activities.getItems({ text: `infosysNav.${label}` });
      expect(await item.isDisabled()).toBe(true);
      expect(await (await item.host()).getAttribute('href')).toBeNull();
    }
    const [create] = await activities.getItems({ text: 'activities.create' });
    expect(await (await create.host()).getAttribute('href')).toBe('/activities/new');
  });

  describe('participant quick search', () => {
    let form: HTMLFormElement;

    beforeEach(() => {
      component.authService.currentUser.set({
        id: 1,
        username: 'infonaut',
        firstName: '',
        lastName: '',
        email: '',
        roles: [],
        privileges: ['participant_view'],
      });
      component.authService.isAuthenticated.set(true);
      handleInit();
      const toolbar: HTMLElement = fixture.nativeElement;
      const search = toolbar.querySelector<HTMLFormElement>('.toolbar-search');
      if (!search) throw new Error('Expected the participant search form');
      form = search;
    });

    it('does nothing for an empty field or "0"', () => {
      component.searchTerm.set('');
      form.dispatchEvent(new Event('submit', { cancelable: true }));
      component.searchTerm.set('0');
      form.dispatchEvent(new Event('submit', { cancelable: true }));

      httpMock.expectNone('/api/participants/search');
    });

    it('opens the participant found by an exact search', () => {
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      component.searchTerm.set('27000425');
      form.dispatchEvent(new Event('submit', { cancelable: true }));

      const request = httpMock.expectOne('/api/participants/search');
      expect(request.request.body).toEqual({
        steps: [{ quick: '27000425', criteria: null, logic: 'And', combination: 'New' }],
        columns: [],
      });
      request.flush({ directId: 42, rows: [] });

      expect(navigate).toHaveBeenCalledWith(['/participants', 42]);
      expect(component.searchTerm()).toBe('');
    });

    it('lists the participants found otherwise', () => {
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      component.searchTerm.set('anna');
      form.dispatchEvent(new Event('submit', { cancelable: true }));
      httpMock.expectOne('/api/participants/search').flush({ directId: null, rows: [] });

      expect(navigate).toHaveBeenCalledWith(['/participants'], { queryParams: { search: '[{"quick":"anna"}]' } });
    });
  });

  it.each([
    { firstName: 'Admin', lastName: 'User', expected: 'Admin User', initials: 'AU', compact: false },
    { firstName: '', lastName: '', expected: 'ada', initials: 'AD', compact: true },
  ])(
    'lets $expected change language and log out from the account menu (compact=$compact)',
    async ({ firstName, lastName, expected, initials, compact }) => {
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
      component.compact.set(compact);
      fixture.detectChanges();

      const trigger = toolbar.querySelector<HTMLButtonElement>('.account-trigger');
      if (!trigger) throw new Error('Expected the account menu trigger');
      expect(trigger.textContent?.trim()).toBe(initials);
      expect(toolbar.querySelector('.toolbar-search')).toBeNull();
      expect(toolbar.querySelector('.lang-switcher-btn')).toBeNull();
      expect(toolbar.querySelector('button[title="nav.logout"]')).toBeNull();

      const loader = TestbedHarnessEnvironment.loader(fixture);
      const menu = await loader.getHarness(MatMenuHarness.with({ selector: '.account-trigger' }));
      await menu.open();
      const panel = TestBed.inject(OverlayContainer).getContainerElement();
      expect(panel.querySelector('.account-details strong')?.textContent?.trim()).toBe(expected);
      expect(panel.querySelector('.account-details span')?.textContent?.trim()).toBe('ada@example.com');
      expect(panel.querySelector('a')?.getAttribute('href')).toBe('/profile');

      await menu.clickItem({ text: /nav\.language/ }, { text: /nav\.danish/ });
      httpMock.expectOne('/assets/i18n/da.json').flush({});
      expect(component.translationService.currentLang()).toBe('da');

      await menu.clickItem({ text: /nav\.logout/ });
      expect(TestBed.inject(Router).url).toBe('/login');
      expect(toolbar.querySelector('.account-trigger')).toBeNull();
      expect(toolbar.querySelector('.lang-switcher-btn')).not.toBeNull();
    },
  );
});
