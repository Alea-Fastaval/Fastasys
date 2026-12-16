import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, type Routes } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuthService } from '@shared/services';
import type { AuthUser } from '@shared/types';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { routes } from './app.routes';
import { clearAccessPreview, storeAccessPreview } from './shared/services/preview-storage';

@Component({ template: '{{ title }}' })
class RoutePage {
  readonly title = 'Route reached';
}

const examples = {
  activities: 'activities',
  'activities/new': 'activities/new',
  'management/activity-settings': 'management/activity-settings',
  'activities/42': 'activities/:id',
  'participants/42': 'participants/:id',
  'participants/42/edit': 'participants/:id/edit',
  'participants/42/activities': 'participants/:id/activities',
  'resources/food/admin': 'resources/food/admin',
  'resources/food/pickup': 'resources/food/pickup',
  'hero-force': 'hero-force',
  'user-management/aarshjul': 'user-management/aarshjul',
  'sales-outlets': 'sales-outlets',
  boardgames: 'boardgames',
} as const;

// Use the actual application routes' guards and a common test component, with no business-data calls.
const protectedRoutes: Routes = routes
  .filter(route => Object.values<string>(examples).includes(route.path ?? ''))
  .map(({ path, canActivate }) => ({ path, canActivate, component: RoutePage }));

const cases: { path: keyof typeof examples; privileges: string[]; allowed: boolean }[] = [
  { path: 'activities', privileges: [], allowed: false },
  { path: 'activities', privileges: ['activity_view'], allowed: true },
  { path: 'activities/42', privileges: ['activity_view'], allowed: true },
  { path: 'activities/42', privileges: ['team_assignment_edit'], allowed: true },
  { path: 'activities/new', privileges: ['team_assignment_edit'], allowed: false },
  { path: 'activities/new', privileges: ['activity_view'], allowed: false },
  { path: 'activities/new', privileges: ['activity_edit'], allowed: true },
  { path: 'activities/new', privileges: ['activity_settings_edit'], allowed: false },
  { path: 'management/activity-settings', privileges: ['activity_edit'], allowed: false },
  { path: 'management/activity-settings', privileges: ['activity_settings_edit'], allowed: true },
  { path: 'participants/42', privileges: ['participant_view'], allowed: true },
  { path: 'participants/42/edit', privileges: ['participant_view'], allowed: false },
  { path: 'participants/42/edit', privileges: ['participant_edit'], allowed: true },
  { path: 'participants/42/activities', privileges: ['participant_edit'], allowed: false },
  { path: 'participants/42/activities', privileges: ['participant_edit', 'activity_edit'], allowed: false },
  { path: 'participants/42/activities', privileges: ['participant_edit', 'team_assignment_edit'], allowed: true },
  { path: 'resources/food/admin', privileges: ['food_distribute_edit'], allowed: false },
  { path: 'resources/food/pickup', privileges: ['food_distribute_edit'], allowed: true },
  { path: 'hero-force', privileges: ['hero_force_view'], allowed: true },
  { path: 'user-management/aarshjul', privileges: [], allowed: false },
  { path: 'user-management/aarshjul', privileges: ['annual_calendar_edit'], allowed: true },
  { path: 'sales-outlets', privileges: [], allowed: false },
  { path: 'sales-outlets', privileges: ['sales_outlet_edit'], allowed: true },
  { path: 'boardgames', privileges: [], allowed: false },
  { path: 'boardgames', privileges: ['boardgame_distribute_edit'], allowed: true },
];

describe('Fastasys access routing', () => {
  function setup(privileges: string[] = [], preview = false) {
    const actor: AuthUser = { id: 1, username: 'actor', firstName: '', lastName: '', email: '', roles: [], privileges };
    if (preview) {
      actor.roles.push('Admin');
      storeAccessPreview({
        actorId: 1,
        ticket: 'preview-ticket',
        expiresAt: '2027-03-24T11:00:00Z',
        user: { ...actor, id: 2, roles: [], privileges: [] },
      });
    }
    const exp = Math.floor(Date.now() / 1000) + 60;
    localStorage.setItem('fastasys_auth_token', `header.${btoa(JSON.stringify({ exp }))}.signature`);
    localStorage.setItem('fastasys_auth_user', JSON.stringify(actor));
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', pathMatch: 'full', component: RoutePage },
          ...protectedRoutes,
          ...routes.filter(route => route.path === '**'),
        ]),
      ],
    });
    return TestBed.inject(HttpTestingController);
  }

  afterEach(() => {
    localStorage.clear();
    clearAccessPreview();
  });

  it.each(cases)('checks a direct $path URL with $privileges: $allowed', async ({ path, privileges, allowed }) => {
    const http = setup();
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/' + path);
    (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({ userId: '1', privileges });
    await navigation;
    expect(TestBed.inject(Router).url).toBe(allowed ? '/' + path : '/');
    http.verify();
  });

  it('does not trust an old cached sales grant after membership access is revoked', async () => {
    const http = setup(['sales_outlet_view']);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/sales-outlets');
    (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({ userId: '1', privileges: [] });
    await navigation;
    expect(TestBed.inject(Router).url).toBe('/');
    expect(TestBed.inject(AuthService).hasPrivilege('sales_outlet_view')).toBe(false);
    http.verify();
  });

  it('keeps target access separate from the original admin in preview', async () => {
    const http = setup([], true);
    const harness = await RouterTestingHarness.create();
    const read = harness.navigateByUrl('/activities/42');
    (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({ userId: '2', privileges: ['activity_view'] });
    await read;
    expect(TestBed.inject(Router).url).toBe('/activities/42');

    const write = harness.navigateByUrl('/activities/new');
    (await vi.waitFor(() => http.expectOne('/api/auth/me'))).flush({ userId: '2', privileges: ['activity_view'] });
    await write;
    expect(TestBed.inject(Router).url).toBe('/');
    const actor = JSON.parse(localStorage.getItem('fastasys_auth_user') ?? '{}');
    expect(actor.roles).toEqual(['Admin']);
    expect(actor.privileges).toEqual([]);
    http.verify();
  });

  it('sends an unrecognized route to Dashboard rather than Participants', async () => {
    const http = setup();
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/unrecognized');
    expect(TestBed.inject(Router).url).toBe('/');
    http.verify();
  });
});
