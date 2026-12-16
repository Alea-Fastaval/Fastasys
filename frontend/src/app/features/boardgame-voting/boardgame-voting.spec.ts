import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuthService, TranslationService } from '@shared/services';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { routes } from '../../app.routes';
import { ScenarioJuryComponent } from '../scenario-voting/scenario-voting';
import { BoardgameVotingComponent } from './boardgame-voting';

@Component({ template: '{{ title }}' })
class DashboardStub {
  protected readonly title = 'Dashboard';
}

describe('Board-game voting results route', () => {
  const page = '/activities/boardgame-voting';
  const api = '/api/boardgame-voting/results';

  async function setup(privileges = ['boardgame_vote_view']) {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: '', pathMatch: 'full', component: DashboardStub },
          ...routes.filter(route => route.path),
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: AuthService,
          useValue: {
            hasUnexpiredToken: () => true,
            getToken: () => 'test',
            hasPrivilege: (...keys: string[]) => keys.some(key => privileges.includes(key)),
            syncSessionPrivileges: () => undefined,
          },
        },
        {
          provide: TranslationService,
          useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
        },
      ],
    });
    const harness = await RouterTestingHarness.create();
    const http = TestBed.inject(HttpTestingController);
    return {
      harness,
      http,
      session: () => http.expectOne('/api/auth/me').flush({ userId: 1, privileges }),
    };
  }

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('renders the ranked results through the actual guarded route and refreshes on click', async () => {
    const { harness, http, session } = await setup();
    const opened = harness.navigateByUrl(page, BoardgameVotingComponent);
    await vi.waitFor(session);
    await opened;
    const element = harness.routeNativeElement;
    if (!element) throw new Error('Expected the results route to render.');
    expect(element.querySelector('[role=status]')?.textContent).toContain('boardgameVoting.loading');
    const req = http.expectOne(api);
    expect(req.request.method).toBe('GET');
    req.flush({
      year: 2026,
      ballotCount: 6,
      rows: [
        { gameId: 9, title: 'Egern', place: 1, firstPreferences: 2, ballotAppearances: 4 },
        { gameId: 4, title: 'Komet', place: 1, firstPreferences: 2, ballotAppearances: 4 },
        { gameId: 6, title: 'Kort', place: 3, firstPreferences: 2, ballotAppearances: 2 },
      ],
    });
    harness.detectChanges();
    expect(element.querySelector('h2')?.textContent).toContain('2026');
    expect(Array.from(element.querySelectorAll('tbody tr')).map(row => row.children[1]?.textContent?.trim())).toEqual([
      'Egern',
      'Komet',
      'Kort',
    ]);
    const titleHeader = Array.from(element.querySelectorAll('th')).find(header =>
      header.textContent?.includes('boardgameVoting.game'),
    );
    if (!titleHeader) throw new Error('Expected a sortable game column.');
    titleHeader.click();
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(titleHeader.getAttribute('aria-sort')).toBe('ascending');

    element.querySelector<HTMLButtonElement>('app-button button')?.click();
    http.expectOne(api).flush({ year: null, ballotCount: 0, rows: [] });
    harness.detectChanges();
    expect(element.textContent).toContain('boardgameVoting.noSource');
    expect(element.querySelector('table')).toBeNull();
  });

  it('keeps the two jury routes and their result requests separate', async () => {
    const { harness, http, session } = await setup(['scenario_vote_jury']);
    const boardgame = harness.navigateByUrl(page, DashboardStub);
    await vi.waitFor(session);
    await boardgame;
    http.expectNone(api);

    const scenario = harness.navigateByUrl('/activities/scenario-voting', ScenarioJuryComponent);
    await vi.waitFor(session);
    await scenario;
    http.expectOne('/api/scenario-voting/results').flush([]);
    http.expectNone('/api/scenario-voting/sessions');
  });

  it('does not navigate to results for activity editors without the dedicated right', async () => {
    const { harness, http, session } = await setup(['activity_edit']);
    const opened = harness.navigateByUrl(page, DashboardStub);
    await vi.waitFor(session);
    await opened;
    expect(TestBed.inject(Router).url).toBe('/');
    http.expectNone(api);
  });
});
