import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from '@shared/services';
import { DashboardLiveStatus } from '../../services/dashboard-live.service';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { SleepPlanningStatus } from '@features/lodging/public-api';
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
          { path: 'feedback', children: [] },
          { path: 'participants/overnight', children: [] },
          { path: 'activities', children: [] },
          { path: 'economy/overview', children: [] },
          { path: 'activities/:id', children: [] },
          { path: 'boardgames', children: [] },
          { path: 'sales-outlets', children: [] },
          { path: 'wear/types/:id', children: [] },
          { path: 'resources/rooms', children: [] },
          { path: 'user-management/users', children: [] },
          { path: 'user-management/roles', children: [] },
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

  it('keeps Signup directly before Admin, anchoring only the desktop Admin group', async () => {
    const menu = sidebar.querySelector('.fs-menu');
    const signup = sidebar.querySelector('button[data-menu-key="nav.signup"]')?.closest('li');
    const admin = sidebar.querySelector('button[data-menu-key="nav.admin"]')?.closest('li');
    expect(signup?.nextElementSibling).toBe(admin);
    expect(menu?.lastElementChild).toBe(admin);
    expect(menu?.classList.contains('fs-menu-fill')).toBe(false);
    expect(admin?.classList.contains('fs-menu-bottom-aligned')).toBe(false);

    fixture.componentRef.setInput('anchorAdmin', true);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(menu?.classList.contains('fs-menu-fill')).toBe(true);
    expect(admin?.classList.contains('fs-menu-bottom-aligned')).toBe(true);
    expect(signup?.classList.contains('fs-menu-bottom-aligned')).toBe(false);
    await click('button[data-menu-key="nav.admin"]');
    expect(admin?.querySelector('a[href="/user-management/users"]')).not.toBeNull();
    expect(admin?.querySelector('a[href="/user-management/components"]')).not.toBeNull();

    TestBed.inject(AuthService).currentUser.update(
      user => user && { ...user, roles: [], privileges: ['signup_form_edit'] },
    );
    fixture.detectChanges();
    await fixture.whenStable();
    expect(menu?.lastElementChild).toBe(signup);
    expect(menu?.querySelector('.fs-menu-bottom-aligned')).toBeNull();
  });

  it('centers the beta feedback button between regular navigation and the Admin group, or after regular navigation', async () => {
    const auth = TestBed.inject(AuthService);
    auth.currentUser.update(user => user && { ...user, roles: [], privileges: ['signup_form_edit', 'audit_log_view'] });
    auth.isAuthenticated.set(true);
    fixture.componentRef.setInput('anchorAdmin', true);
    fixture.detectChanges();
    await fixture.whenStable();

    const feedback = sidebar.querySelector('a[href="/feedback"]');
    const signup = sidebar.querySelector('button[data-menu-key="nav.signup"]')?.closest('li');
    const admin = sidebar.querySelector('button[data-menu-key="nav.admin"]')?.closest('li');
    expect(signup?.nextElementSibling).toBe(feedback?.closest('li'));
    expect(feedback?.closest('li')?.nextElementSibling).toBe(admin);
    expect(admin?.classList.contains('fs-menu-bottom-aligned')).toBe(true);
    expect(feedback?.textContent?.trim()).toContain('feedback.button');

    await click('a[href="/feedback"]');
    expect(router.url).toBe('/feedback');

    auth.currentUser.update(user => user && { ...user, privileges: ['signup_form_edit'] });
    fixture.componentRef.setInput('anchorAdmin', false);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(sidebar.querySelector('.fs-menu')?.lastElementChild?.querySelector('a[href="/feedback"]')).not.toBeNull();

    fixture.componentRef.setInput('collapsed', true);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(sidebar.querySelector('a[href="/feedback"]')?.getAttribute('aria-label')).toBe('feedback.buttonLabel');
    expect(sidebar.querySelector('a[href="/feedback"]')?.textContent?.trim()).toBe('feedback.beta');

    auth.isAuthenticated.set(false);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(sidebar.querySelector('a[href="/feedback"]')).toBeNull();
  });

  it('does not expose the retired Tasks page to administrators', () => {
    expect(sidebar.querySelector('a[href="/communications"]')).toBeNull();
    expect(sidebar.textContent).not.toContain('nav.tasks');
  });

  it('links directly to Rooms without a submenu and marks the link active', async () => {
    const rooms = 'a[href="/resources/rooms"]';
    expect(sidebar.querySelectorAll(rooms)).toHaveLength(1);
    expect(sidebar.querySelector(rooms)?.textContent?.trim()).toBe('nav.rooms');
    expect(sidebar.querySelector('button[data-menu-key="nav.rooms"]')).toBeNull();
    expect(sidebar.textContent).not.toContain('nav.sleepingStatistics');

    await click(rooms);
    expect(router.url).toBe('/resources/rooms');
    expect(sidebar.querySelector(rooms)?.getAttribute('aria-current')).toBe('page');
  });

  it('renders the board games and food icons without duplicating their accessible labels', async () => {
    await fixture.whenStable();
    const dice = sidebar.querySelector('a[href="/boardgames"] span[aria-hidden="true"]');
    const food = sidebar.querySelector('button[data-menu-key="nav.foodMenu"] span[aria-hidden="true"]');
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

  it('shows one Admin destination for users and roles with the matching active item', async () => {
    await click('button[data-menu-key="nav.admin"]');
    for (const [path, icon] of [
      ['users', 'team'],
      ['aarshjul', 'calendar'],
      ['organizer-areas', 'profile'],
      ['components', 'appstore'],
    ]) {
      const link = sidebar.querySelector(`a[href="/user-management/${path}"]`);
      expect(link?.querySelector(`[aria-hidden="true"] svg[data-icon="${icon}"]`)).not.toBeNull();
      expect(link?.textContent?.trim()).toBeTruthy();
    }
    const account = 'a[href="/user-management/users"]';
    expect(sidebar.querySelector(account)?.textContent?.trim()).toBe('nav.usersAndRoles');
    expect(sidebar.querySelector('a[href="/user-management/roles"], a[href="/user-management/rights"]')).toBeNull();

    await click(account);
    expect(router.url).toBe('/user-management/users');
    expect(sidebar.querySelector(account + '[aria-current="page"]')).not.toBeNull();

    await router.navigateByUrl('/user-management/roles');
    await fixture.whenStable();
    expect(sidebar.querySelector(account + '[aria-current="page"]')).not.toBeNull();

    TestBed.inject(AuthService).currentUser.update(user => user && { ...user, roles: [], privileges: ['role_edit'] });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(sidebar.querySelector(account)).toBeNull();
  });

  it('gates the operations log and audit history independently', async () => {
    const user = TestBed.inject(AuthService).currentUser;
    user.update(current => current && { ...current, roles: [], privileges: ['syslog_view'] });
    fixture.detectChanges();
    await click('button[data-menu-key="nav.admin"]');
    expect(sidebar.querySelector('a[href="/user-management/log"]')).not.toBeNull();
    expect(sidebar.querySelector('a[href="/user-management/audit"]')).toBeNull();

    user.update(current => current && { ...current, roles: [], privileges: ['audit_log_view'] });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(sidebar.querySelector('a[href="/user-management/log"]')).toBeNull();
    expect(sidebar.querySelector('a[href="/user-management/audit"]')).not.toBeNull();
  });

  it('marks the component catalogue active and does not offer it to non-admins', async () => {
    await click('button[data-menu-key="nav.admin"]');
    await click('a[href="/user-management/components"]');
    expect(router.url).toBe('/user-management/components');
    const catalog = sidebar.querySelector('a[href="/user-management/components"][aria-current="page"]');
    expect(catalog).not.toBeNull();
    const row = catalog?.closest('li');
    expect(row?.parentElement?.lastElementChild).toBe(row);
    expect(row?.previousElementSibling?.classList.contains('fs-menu-divider')).toBe(true);
    expect(row?.previousElementSibling?.previousElementSibling?.querySelector('a')?.getAttribute('href')).toBe(
      '/user-management/audit',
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

    const economy = 'button[data-menu-key="nav.economy"]';
    const overview = 'a[href="/economy/overview"]';
    await click(economy);
    await click(overview);

    expect(sidebar.querySelector(economy)?.getAttribute('aria-expanded')).toBe('true');
    expect(sidebar.querySelector(overview)?.getAttribute('aria-current')).toBe('page');
  });

  it('uses the inline submenu and leaves out destinations that cannot be opened', async () => {
    const participants = 'button[data-menu-key="nav.participants"]';
    const activities = 'button[data-menu-key="nav.activities"]';

    await click(participants);
    expect(sidebar.querySelector(participants)?.getAttribute('aria-expanded')).toBe('true');

    await click(activities);
    expect(sidebar.querySelector(participants)?.getAttribute('aria-expanded')).toBe('false');
    expect(sidebar.querySelector(activities)?.getAttribute('aria-expanded')).toBe('true');
    const destination = Array.from(sidebar.querySelectorAll<HTMLButtonElement>('.fs-menu-links button')).find(
      item => item.textContent?.trim() === 'nav.importExportActivities',
    );
    expect(destination).toBeUndefined();
    expect(sidebar.querySelector('a[href="/activities/new"]')).toBeNull();
  });

  it('keeps All Teams, removes the redundant shortcut and gates board-game voting separately', async () => {
    const activities = 'button[data-menu-key="nav.activities"]';
    const result = 'a[href="/activities/boardgame-voting"]';

    await click(activities);
    expect(sidebar.querySelector('a[href="/runs"]')).not.toBeNull();
    expect(sidebar.querySelector('a[href="/runs?type=BoardGame"]')).toBeNull();
    expect(sidebar.querySelector(result)).not.toBeNull();

    const currentUser = TestBed.inject(AuthService).currentUser;
    currentUser.update(current => current && { ...current, roles: [], privileges: ['activity_edit'] });
    fixture.detectChanges();
    expect(sidebar.querySelector(result)).toBeNull();

    currentUser.update(current => current && { ...current, privileges: ['boardgame_vote_view'] });
    fixture.detectChanges();
    expect(sidebar.querySelector(result)).not.toBeNull();
    expect(sidebar.querySelector('a[href="/runs"]')).toBeNull();
    expect(sidebar.querySelector('a[href="/activities/scenario-voting"]')).toBeNull();

    currentUser.update(current => current && { ...current, privileges: ['scenario_vote_jury'] });
    fixture.detectChanges();
    expect(sidebar.querySelector(result)).toBeNull();
    expect(sidebar.querySelector('a[href="/activities/scenario-voting"]')).not.toBeNull();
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
    expect(sidebar.querySelector('button[data-menu-key="nav.wear"]')).toBeNull();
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
    signIn(['junior_waitlist_manage']);
    expect(links('nav.signup')).toEqual([]);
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

  it('shows no unusable modules to a signed-in user without rights', () => {
    const user = TestBed.inject(AuthService).currentUser;
    user.update(current => current && { ...current, roles: [], privileges: [] });
    fixture.detectChanges();

    expect(fixture.componentInstance.items().map(item => item.key)).toEqual(['nav.overview', 'annualCalendar.title']);
    expect(sidebar.querySelector('a[href="/aarshjul"]')).not.toBeNull();
    expect(sidebar.querySelector('a[href="/"]')).not.toBeNull();
  });

  it.each([
    ['activity_view', 'nav.activities', ['/activities', '/runs']],
    ['activity_edit', 'nav.activities', ['/activities', '/runs']],
    ['team_assignment_edit', 'nav.activities', ['/activities', '/runs']],
    ['activity_settings_edit', 'nav.activities', ['/management/activity-settings']],
    ['participant_view', 'nav.participants', ['/participants', '/participants', '/participants/organizers']],
    ['lodging_view', 'nav.participants', ['/participants/overnight']],
    ['lodging_edit', 'nav.participants', ['/participants/overnight']],
    ['food_distribute_edit', 'nav.foodMenu', ['/resources/food/pickup']],
    ['hero_force_view', 'nav.heroForceMenu', ['/hero-force']],
    ['hero_force_management', 'nav.heroForceMenu', ['/hero-force', '/hero-force/coordination']],
    ['budget_area_view', 'nav.economy', ['/economy/budget']],
    ['annual_calendar_edit', 'nav.admin', ['/user-management/aarshjul']],
    ['email_template_view', 'nav.admin', ['/user-management/email-templates']],
  ] as const)('shows only permitted %s children', (privilege, parent, expected) => {
    const user = TestBed.inject(AuthService).currentUser;
    user.update(current => current && { ...current, roles: [], privileges: [privilege] });
    fixture.detectChanges();

    const group = fixture.componentInstance.items().find(item => item.key === parent);
    expect(group && 'children' in group && group.children.map(link => link.route)).toEqual(expected);
  });

  it.each([
    ['room_view', '/resources/rooms'],
    ['room_edit', '/resources/rooms'],
    ['boardgame_view', '/boardgames'],
    ['boardgame_distribute_edit', '/boardgames'],
    ['sales_outlet_view', '/sales-outlets'],
    ['sales_outlet_edit', '/sales-outlets'],
  ] as const)('shows %s in the sidebar without unrelated destinations', (privilege, href) => {
    const user = TestBed.inject(AuthService).currentUser;
    user.update(current => current && { ...current, roles: [], privileges: [privilege] });
    fixture.detectChanges();

    expect(Array.from(sidebar.querySelectorAll('a')).map(link => link.getAttribute('href'))).toEqual([
      '/',
      '/aarshjul',
      href,
    ]);
  });

  it('routes a persisted capacity warning into the affected workspace without hiding the active link', async () => {
    const state = TestBed.inject(SleepPlanningStatus);
    state.conflictCount.set(2);
    fixture.detectChanges();
    await router.navigateByUrl('/participants/overnight?tab=stats');
    await fixture.whenStable();
    const link = sidebar.querySelector('a[href="/participants/overnight?conflicts=1"]');
    expect(link?.getAttribute('aria-current')).toBe('page');
    expect(link?.getAttribute('aria-label')).toContain('nav.lodgingConflict');
    expect(sidebar.querySelector('button[data-menu-key="nav.participants"] .fs-menu-warning')).not.toBeNull();

    state.conflictCount.set(0);
    fixture.detectChanges();
    expect(sidebar.querySelector('a[href="/participants/overnight"] .fs-menu-warning')).toBeNull();
  });

  it('marks the single Wear entry active on nested Wear pages', async () => {
    await router.navigateByUrl('/wear/types/3');
    await fixture.whenStable();
    expect(sidebar.querySelector('a[href="/wear"][aria-current="page"]')).not.toBeNull();
    expect(sidebar.querySelector('.fs-menu-group-active button[data-menu-key="nav.admission"]')).toBeNull();
  });

  it('highlights participant search separately and supports a collapsed sidebar', async () => {
    await router.navigateByUrl('/participants?showSearch=true');
    await fixture.whenStable();
    expect(sidebar.querySelector('a[aria-current="page"]')?.getAttribute('href')).toBe('/participants?showSearch=true');

    fixture.componentRef.setInput('collapsed', true);
    fixture.detectChanges();
    expect(sidebar.querySelector('.ant-menu-inline-collapsed')).not.toBeNull();
    expect(sidebar.querySelector('a[href="/boardgames"]')?.getAttribute('aria-label')).toBe('nav.boardgames');
  });

  it('shows dashboard status only on the active dashboard destination, including collapsed and reconnecting states', async () => {
    const status = TestBed.inject(DashboardLiveStatus);
    const link = () => sidebar.querySelector('a[href="/"]');
    const badge = () => link()?.querySelector('.fs-menu-status');
    await router.navigateByUrl('/');
    await fixture.whenStable();
    expect(badge()).toBeNull();

    status.activate();
    fixture.detectChanges();
    expect(badge()?.textContent?.trim()).toBe('dashboard.connectingLabel');
    status.connectionChanged(true);
    status.snapshotReceived(status.snapshotEpoch());
    fixture.detectChanges();
    expect(badge()?.getAttribute('data-status-tone')).toBe('live');
    expect(badge()?.textContent?.trim()).toBe('dashboard.live');
    expect(link()?.getAttribute('aria-label')).toContain('dashboard.live');
    expect(badge()?.getAttribute('role')).toBe('status');

    status.stale.set(true);
    fixture.detectChanges();
    expect(badge()?.getAttribute('data-status-tone')).toBe('stale');
    expect(badge()?.textContent?.trim()).toBe('dashboard.staleLabel');
    status.stale.set(false);
    status.connectionChanged(false);
    fixture.detectChanges();
    expect(badge()?.textContent?.trim()).toBe('dashboard.connectingLabel');
    expect(link()?.getAttribute('aria-label')).toContain('dashboard.liveUnavailable');

    fixture.componentRef.setInput('collapsed', true);
    fixture.detectChanges();
    expect(badge()?.querySelector('.fs-menu-status-dot')).not.toBeNull();
    expect(badge()?.textContent?.trim()).toBe('');
    expect(link()?.getAttribute('aria-label')).toContain('dashboard.liveUnavailable');

    await router.navigateByUrl('/boardgames');
    await fixture.whenStable();
    expect(badge()).toBeNull();
    status.deactivate();
    await router.navigateByUrl('/');
    await fixture.whenStable();
    expect(badge()).toBeNull();
  });
});
