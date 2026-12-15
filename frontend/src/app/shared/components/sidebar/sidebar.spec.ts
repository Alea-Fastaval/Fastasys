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
          { path: 'economy/overview', children: [] },
          { path: 'activities/:id', children: [] },
          { path: 'boardgames', children: [] },
          { path: 'sales-outlets', children: [] },
          { path: 'wear/types/:id', children: [] },
          { path: 'user-management/roles', children: [] },
          { path: 'user-management/rights', children: [] },
          { path: 'user-management/components', children: [] },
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

  it('only offers All rooms and disabled Sleeping statistics in the Rooms submenu', async () => {
    const trigger = 'button[data-menu-key="infosysNav.rooms"]';
    await click(trigger);
    const group = sidebar.querySelector(trigger)?.closest('li');
    const items = [...(group?.querySelectorAll('.fs-menu-links > li') ?? [])];
    expect(items.map(item => item.textContent?.trim())).toEqual([
      'infosysNav.allRooms',
      'infosysNav.sleepingStatistics',
    ]);
    expect(items[0].querySelector('a[href="/resources/rooms"]')).not.toBeNull();
    expect(items[1].querySelector('button[disabled]')).not.toBeNull();
  });

  it('renders the board games and food icons without duplicating their accessible labels', async () => {
    await fixture.whenStable();
    const dice = sidebar.querySelector('a[href="/boardgames"] span[aria-hidden="true"]');
    const food = sidebar.querySelector('button[data-menu-key="infosysNav.food"] span[aria-hidden="true"]');
    expect(dice?.querySelector('svg[data-icon="phosphor:dice-five-bold"]')).not.toBeNull();
    expect(food?.querySelector('svg[data-icon="phosphor:fork-knife-fill"]')).not.toBeNull();
  });

  it('updates the active destination after each navigation', async () => {
    const selected = () => sidebar.querySelector('a[aria-current="page"]')?.getAttribute('href');
    await router.navigateByUrl('/');
    await fixture.whenStable();
    expect(selected()).toBe('/');

    await click('a[href="/boardgames"]');
    expect(selected()).toBe('/boardgames');

    await click('a[href="/sales-outlets"]');
    expect(selected()).toBe('/sales-outlets');
    expect(sidebar.querySelector('a[href="/shop"]')).toBeNull();

    await router.navigateByUrl('/activities/24?tab=schedule#details');
    await fixture.whenStable();
    const activities = sidebar.querySelector('.fs-menu-group-active button[data-menu-key="nav.activities"]');
    expect(activities?.getAttribute('aria-expanded')).toBe('true');
    expect(sidebar.querySelector('a[href="/"][aria-current="page"]')).toBeNull();

    await click('a[href="/"]');
    expect(selected()).toBe('/');
  });

  it('opens Roles and Rights as different Admin destinations with the matching active item', async () => {
    await click('button[data-menu-key="infosysNav.admin"]');
    for (const [path, icon] of [
      ['users', 'user'],
      ['roles', 'team'],
      ['rights', 'key'],
      ['aarshjul', 'calendar'],
      ['organizer-areas', 'profile'],
      ['components', 'appstore'],
    ]) {
      const link = sidebar.querySelector(`a[href="/user-management/${path}"]`);
      expect(link?.querySelector(`[aria-hidden="true"] svg[data-icon="${icon}"]`)).not.toBeNull();
      expect(link?.textContent?.trim()).toBeTruthy();
    }
    await click('a[href="/user-management/roles"]');
    expect(router.url).toBe('/user-management/roles');
    expect(sidebar.querySelector('a[href="/user-management/roles"][aria-current="page"]')).not.toBeNull();
    await click('a[href="/user-management/rights"]');
    expect(router.url).toBe('/user-management/rights');
    expect(sidebar.querySelector('a[href="/user-management/rights"][aria-current="page"]')).not.toBeNull();
    expect(sidebar.querySelector('a[href="/user-management/roles"][aria-current="page"]')).toBeNull();
  });

  it('marks the component catalogue active and does not offer it to non-admins', async () => {
    await click('button[data-menu-key="infosysNav.admin"]');
    await click('a[href="/user-management/components"]');
    expect(router.url).toBe('/user-management/components');
    const catalog = sidebar.querySelector('a[href="/user-management/components"][aria-current="page"]');
    expect(catalog).not.toBeNull();
    const row = catalog?.closest('li');
    expect(row?.parentElement?.lastElementChild).toBe(row);
    expect(row?.previousElementSibling?.classList.contains('fs-menu-divider')).toBe(true);
    expect(row?.previousElementSibling?.previousElementSibling?.querySelector('a')?.getAttribute('href')).toBe(
      '/user-management/email-templates',
    );

    const user = TestBed.inject(AuthService).currentUser;
    user.update(current => current && { ...current, roles: [], privileges: ['email_template_edit'] });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(sidebar.querySelector('a[href="/user-management/components"]')).toBeNull();
    expect(sidebar.querySelector('.fs-menu-divider')).toBeNull();
  });

  it('keeps Economy open and marks its accounting overview when selected', async () => {
    await router.navigateByUrl('/activities/24');
    await fixture.whenStable();

    const economy = 'button[data-menu-key="infosysNav.economy"]';
    const overview = 'a[href="/economy/overview"]';
    await click(economy);
    await click(overview);

    expect(sidebar.querySelector(economy)?.getAttribute('aria-expanded')).toBe('true');
    expect(sidebar.querySelector(overview)?.getAttribute('aria-current')).toBe('page');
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

  // Wear, Tilmelding and Indgang retain separate privileges
  it('shows one Wear entry and retains the Tilmelding and Indgang privileges', () => {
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
    expect(sidebar.querySelectorAll('a[href="/wear"]')).toHaveLength(1);
    expect(sidebar.querySelector('button[data-menu-key="infosysNav.wear"]')).toBeNull();
    expect(sidebar.querySelector('a[href="/resources/tickets"]')).toBeNull();
    signIn(['wear_distribute_edit']);
    expect(sidebar.querySelectorAll('a[href="/wear"]')).toHaveLength(1);
    expect(sidebar.querySelector('a[href="/wear/handout"]')).toBeNull();

    signIn(['entrance_view']);
    expect(sidebar.querySelector('a[href="/wear"]')).toBeNull();
    expect(sidebar.querySelectorAll('a[href="/resources/tickets"]')).toHaveLength(1);
    expect(links('nav.signup')).toEqual([]);
    signIn(['entrance_edit', 'signup_form_edit']);
    expect(sidebar.querySelectorAll('a[href="/resources/tickets"]')).toHaveLength(1);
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

  it('marks the single Wear entry active on nested Wear pages', async () => {
    await router.navigateByUrl('/wear/types/3');
    await fixture.whenStable();
    expect(sidebar.querySelector('a[href="/wear"][aria-current="page"]')).not.toBeNull();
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
