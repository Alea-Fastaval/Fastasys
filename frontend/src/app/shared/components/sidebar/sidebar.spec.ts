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
