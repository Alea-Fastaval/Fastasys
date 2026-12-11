import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from '@shared/services';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { Sidebar } from './sidebar';

describe('Sidebar', () => {
  let fixture: ComponentFixture<Sidebar>;
  let router: Router;
  let sidebar: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [Sidebar],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', pathMatch: 'full', children: [] },
          { path: 'participants', children: [] },
          { path: 'activities', children: [] },
          { path: 'activities/:id', children: [] },
          { path: 'boardgames', children: [] },
          { path: 'shop', children: [] },
          { path: 'wear/types/:id', children: [] },
          { path: 'user-management/roles', children: [] },
          { path: 'user-management/rights', children: [] },
        ]),
      ],
    });
    TestBed.inject(AuthService).currentUser.set({
      id: 1,
      username: 'admin',
      firstName: 'Admin',
      lastName: 'User',
      email: '',
      roles: ['Admin'],
      privileges: [],
    });
    router = TestBed.inject(Router);
    fixture = TestBed.createComponent(Sidebar);
    sidebar = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/assets/i18n/en.json').flush({});
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  async function click(selector: string): Promise<void> {
    const element = sidebar.querySelector<HTMLElement>(selector);
    if (!element) throw new Error('Expected navigation item: ' + selector);
    element.click();
    await fixture.whenStable();
  }

  it('does not expose the retired Tasks page to administrators', () => {
    expect(sidebar.querySelector('a[href="/communications"]')).toBeNull();
    expect(sidebar.textContent).not.toContain('infosysNav.tasks');
  });

  it('updates the active destination after each navigation', async () => {
    const selected = () => sidebar.querySelector('a[aria-current="page"]')?.getAttribute('href');
    await router.navigateByUrl('/');
    await fixture.whenStable();
    expect(selected()).toBeUndefined();

    await click('a[href="/boardgames"]');
    expect(selected()).toBe('/boardgames');

    await click('a[href="/shop"]');
    expect(selected()).toBe('/shop');

    await router.navigateByUrl('/activities/24?tab=schedule#details');
    await fixture.whenStable();
    const activities = sidebar.querySelector('.fs-menu-group-active button[data-menu-key="nav.activities"]');
    expect(activities?.getAttribute('aria-expanded')).toBe('true');
  });

  it('opens Roles and Rights as different Admin destinations with the matching active item', async () => {
    await click('button[data-menu-key="infosysNav.admin"]');
    await click('a[href="/user-management/roles"]');
    expect(router.url).toBe('/user-management/roles');
    expect(sidebar.querySelector('a[href="/user-management/roles"][aria-current="page"]')).not.toBeNull();
    await click('a[href="/user-management/rights"]');
    expect(router.url).toBe('/user-management/rights');
    expect(sidebar.querySelector('a[href="/user-management/rights"][aria-current="page"]')).not.toBeNull();
    expect(sidebar.querySelector('a[href="/user-management/roles"][aria-current="page"]')).toBeNull();
  });

  it('uses the inline submenu and retains disabled entries', async () => {
    const participants = 'button[data-menu-key="nav.participants"]';
    const activities = 'button[data-menu-key="nav.activities"]';

    await click(participants);
    expect(sidebar.querySelector(participants)?.getAttribute('aria-expanded')).toBe('true');

    await click(activities);
    expect(sidebar.querySelector(participants)?.getAttribute('aria-expanded')).toBe('false');
    expect(sidebar.querySelector(activities)?.getAttribute('aria-expanded')).toBe('true');
    const destination = Array.from(sidebar.querySelectorAll<HTMLButtonElement>('.fs-menu-links button')).find(
      item => item.textContent?.trim() === 'infosysNav.importExportActivities',
    );
    expect(destination?.disabled).toBe(true);
    expect(sidebar.querySelector('a[href="/activities/new"]')).not.toBeNull();
  });

  // The ported pages of Infosys's Wear, Indgang and Tilmelding menus, each shown to the users who may open it
  it('links the Wear, Indgang and Tilmelding groups to the pages the user may open', () => {
    const links = (group: string) => {
      const submenu = sidebar.querySelector(`button[data-menu-key="${group}"]`)?.closest('li');
      return Array.from(submenu?.querySelectorAll('.fs-menu-links a') ?? []).map(link => link.getAttribute('href'));
    };
    const signIn = (privileges: string[]) => {
      TestBed.inject(AuthService).currentUser.set({
        id: 2,
        username: 'helper',
        firstName: 'Test',
        lastName: 'Hjælper',
        email: '',
        roles: [],
        privileges,
      });
      fixture.detectChanges();
    };

    signIn(['wear_view']);
    expect(links('infosysNav.wear')).toEqual(['/wear', '/wear/breakdown', '/wear/types']);
    expect(links('infosysNav.admission')).toEqual([]);
    signIn(['wear_distribute_edit']);
    expect(links('infosysNav.wear')).toEqual(['/wear', '/wear/orders', '/wear/orders/unfilled', '/wear/handout']);

    signIn(['entrance_view']);
    expect(links('infosysNav.wear')).toEqual([]);
    expect(links('infosysNav.admission')).toEqual(['/resources/tickets', '/resources/tickets/stats']);
    expect(links('nav.signup')).toEqual([]);
    signIn(['entrance_edit', 'signup_form_edit']);
    expect(links('infosysNav.admission')).toEqual([
      '/resources/tickets',
      '/resources/tickets/new',
      '/resources/tickets/stats',
    ]);
    // "Nulstil tilmelding" is only for the Admin role
    expect(links('nav.signup')).toEqual([
      '/management/signup-pages',
      '/management/signup-preview',
      '/management/signup-settings',
      '/management/signup-submissions',
    ]);
    TestBed.inject(AuthService).currentUser.set({
      id: 1,
      username: 'admin',
      firstName: 'Admin',
      lastName: 'User',
      email: '',
      roles: ['Admin'],
      privileges: [],
    });
    fixture.detectChanges();
    expect(links('nav.signup')).toEqual([
      '/management/signup-pages',
      '/management/signup-preview',
      '/management/signup-settings',
      '/management/signup-submissions',
      '/management/signup-reset',
    ]);
  });

  // Check-in-registrering: participant editors and the check-in privilege, which the Infonaut role has (2026-12-08)
  it('links Check-in-registrering for participant editors and the check-in privilege', () => {
    const links = () => {
      const submenu = sidebar.querySelector('button[data-menu-key="nav.participants"]')?.closest('li');
      return Array.from(submenu?.querySelectorAll('.fs-menu-links a') ?? []).map(link => link.getAttribute('href'));
    };
    const signIn = (privileges: string[]) => {
      TestBed.inject(AuthService).currentUser.set({
        id: 2,
        username: 'helper',
        firstName: 'Test',
        lastName: 'Hjælper',
        email: '',
        roles: [],
        privileges,
      });
      fixture.detectChanges();
    };

    signIn(['participant_view']);
    expect(links()).not.toContain('/check-in');
    signIn(['checkin_edit']);
    expect(links()).toEqual(['/check-in']);
    signIn(['participant_edit']);
    expect(links()).toContain('/check-in');
  });

  it('marks the Wear group active on the wear pages', async () => {
    await router.navigateByUrl('/wear/types/3');
    await fixture.whenStable();
    expect(sidebar.querySelector('.fs-menu-group-active button[data-menu-key="infosysNav.wear"]')).not.toBeNull();
    expect(sidebar.querySelector('.fs-menu-group-active button[data-menu-key="infosysNav.admission"]')).toBeNull();
  });

  it('highlights participant search separately and supports a collapsed sidebar', async () => {
    await router.navigateByUrl('/participants?showSearch=true');
    await fixture.whenStable();
    expect(sidebar.querySelector('a[aria-current="page"]')?.getAttribute('href')).toBe('/participants?showSearch=true');

    fixture.componentRef.setInput('collapsed', true);
    fixture.detectChanges();
    expect(sidebar.querySelector('.ant-menu-inline-collapsed')).not.toBeNull();
    expect(sidebar.querySelector('a[href="/boardgames"]')?.getAttribute('aria-label')).toBe('infosysNav.boardgames');
  });
});
