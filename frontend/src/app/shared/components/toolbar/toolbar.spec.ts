import { OverlayContainer } from '@angular/cdk/overlay';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import '@angular/compiler';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { FestivalYearService } from '@shared/services/festival-year.service';
import { AppearanceService } from '@shared/services/appearance.service';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Toolbar } from './toolbar';

describe('Toolbar Component', () => {
  let component: Toolbar;
  let fixture: ComponentFixture<Toolbar>;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Toolbar],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: 'login', children: [] }])],
    }).compileComponents();

    fixture = TestBed.createComponent(Toolbar);
    component = fixture.componentInstance;
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.match('/api/signup/status').forEach(req => req.flush({ conventionStart: '2027-03-24' }));
    httpMock.verify();
    vi.unstubAllGlobals();
    localStorage.removeItem('fastasys.appearance');
    localStorage.removeItem('fastasys_lang');
    delete document.documentElement.dataset['appearance'];
  });

  const handleInit = () => {
    fixture.detectChanges();
    httpMock.expectOne('/assets/i18n/en.json').flush({});
    httpMock.match('/api/signup/status').forEach(req => req.flush({ conventionStart: '2027-03-24' }));
  };

  const english = { nav: { english: 'English', danish: 'Danish', switchToDanish: 'Switch to Danish' } };
  const menus = () => TestBed.inject(OverlayContainer).getContainerElement();
  const menuItem = (label: string) =>
    Array.from(menus().querySelectorAll<HTMLElement>('[role="menuitem"], [role="menuitemradio"]')).find(
      item => item.textContent?.trim() === label,
    );

  const click = async (target: HTMLElement | null | undefined) => {
    if (!target) throw new Error('Expected a menu trigger or item');
    target.click();
    fixture.detectChanges();
    await fixture.whenStable();
  };

  it('should create toolbar component', () => {
    handleInit();
    const toolbar: HTMLElement = fixture.nativeElement;
    expect(toolbar.querySelector('.lang-switcher-btn')).not.toBeNull();
    expect(toolbar.querySelector('.account-trigger')).toBeNull();
    expect(toolbar.querySelector('.toolbar-search')).toBeNull();
    expect(toolbar.querySelector('.fastival-badge')).toBeNull();
  });

  it('shows feedback for authenticated staff even without participant search access', () => {
    component.authService.currentUser.set({
      id: 1,
      username: 'organizer',
      firstName: '',
      lastName: '',
      email: '',
      roles: [],
      privileges: [],
    });
    component.authService.isAuthenticated.set(true);
    handleInit();
    const toolbar: HTMLElement = fixture.nativeElement;
    expect(toolbar.querySelector('.toolbar-search')).toBeNull();
    expect(toolbar.querySelector('.beta-feedback a')?.getAttribute('href')).toBe('/feedback');
  });

  it('updates the displayed festival year from the centralized setting', () => {
    handleInit();
    const year = TestBed.inject(FestivalYearService);
    const toolbar: HTMLElement = fixture.nativeElement;
    year.set(2027);
    fixture.detectChanges();
    expect(toolbar.querySelector('.fastival-badge')?.textContent?.trim()).toBe('2027');
    year.set(2028);
    fixture.detectChanges();
    expect(toolbar.querySelector('.fastival-badge')?.textContent?.trim()).toBe('2028');
  });

  it('toggles the language directly and ignores a late dictionary for the previous language', async () => {
    fixture.detectChanges();
    httpMock.expectOne('/assets/i18n/en.json').flush(english);
    fixture.detectChanges();
    const toolbar: HTMLElement = fixture.nativeElement;
    const trigger = toolbar.querySelector<HTMLButtonElement>('.lang-switcher-btn button');
    expect(trigger?.textContent?.trim()).toBe('');
    expect(trigger?.getAttribute('aria-label')).toBe('English: Switch to Danish');
    expect(trigger?.querySelector('img')?.getAttribute('src')).toBe('/assets/img/flag_en.svg');
    expect(trigger?.querySelector('img')?.getAttribute('alt')).toBe('');
    expect(trigger?.hasAttribute('aria-haspopup')).toBe(false);

    await click(trigger);
    const lateDanish = httpMock.expectOne('/assets/i18n/da.json');
    expect(trigger?.querySelector('img')?.getAttribute('src')).toBe('/assets/img/flag_dk.svg');
    expect(document.documentElement.lang).toBe('da');
    expect(localStorage.getItem('fastasys_lang')).toBe('da');
    expect(menus().querySelector('[role="menu"]')).toBeNull();

    await click(trigger);
    httpMock.expectOne('/assets/i18n/en.json').flush(english);
    lateDanish.flush({ nav: { switchToDanish: 'Skift til dansk' } });
    fixture.detectChanges();
    expect(trigger?.querySelector('img')?.getAttribute('src')).toBe('/assets/img/flag_en.svg');
    expect(trigger?.getAttribute('aria-label')).toBe('English: Switch to Danish');
    expect(document.documentElement.lang).toBe('en');
    expect(localStorage.getItem('fastasys_lang')).toBe('en');
  });

  it('shows the current theme with an icon and directly switches between light and dark', async () => {
    fixture.detectChanges();
    httpMock.expectOne('/assets/i18n/en.json').flush({
      appearance: { light: 'Light', dark: 'Dark', switchToDark: 'Switch to dark', switchToLight: 'Switch to light' },
    });
    fixture.detectChanges();
    await fixture.whenStable();

    const toolbar: HTMLElement = fixture.nativeElement;
    const trigger = toolbar.querySelector<HTMLButtonElement>('.appearance-trigger button');
    const icon = () => trigger?.querySelector('svg')?.getAttribute('data-icon');
    expect(icon()).toBe('sun');
    expect(trigger?.getAttribute('aria-label')).toBe('Light: Switch to dark');
    expect(trigger?.textContent?.trim()).toBe('');
    expect(trigger?.hasAttribute('aria-haspopup')).toBe(false);
    expect(document.documentElement.dataset['appearance']).toBe('light');
    expect(localStorage.getItem('fastasys.appearance')).toBeNull();

    await click(trigger);
    expect(document.documentElement.dataset['appearance']).toBe('dark');
    expect(localStorage.getItem('fastasys.appearance')).toBe('dark');
    expect(icon()).toBe('moon');
    expect(trigger?.getAttribute('aria-label')).toBe('Dark: Switch to light');
    expect(menus().querySelector('[role="menu"]')).toBeNull();
    const reloaded = TestBed.runInInjectionContext(() => new AppearanceService());
    expect(reloaded.appearance()).toBe('dark');

    await click(trigger);
    expect(document.documentElement.dataset['appearance']).toBe('light');
    expect(localStorage.getItem('fastasys.appearance')).toBe('light');
    expect(icon()).toBe('sun');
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
      expect(form.querySelector('input[type="search"]')).not.toBeNull();
      expect(form.querySelector('app-icon')).not.toBeNull();
      expect(form.querySelector('button')).toBeNull();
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
    { firstName: 'Admin', lastName: 'User', expected: 'Admin User', initials: 'AU', mobileNavigation: false },
    { firstName: '', lastName: '', expected: 'ada', initials: 'AD', mobileNavigation: true },
  ])(
    'lets $expected change language from the toolbar and log out from the account menu (mobile=$mobileNavigation)',
    async ({ firstName, lastName, expected, initials, mobileNavigation }) => {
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
      fixture.componentRef.setInput('mobileNavigation', mobileNavigation);
      fixture.detectChanges();

      const trigger = toolbar.querySelector<HTMLButtonElement>('.account-trigger button');
      if (!trigger) throw new Error('Expected the account menu trigger');
      expect(trigger.textContent?.trim()).toBe(initials);
      expect(toolbar.querySelector('.toolbar-search')).toBeNull();
      expect(toolbar.querySelector('.lang-switcher-btn')).not.toBeNull();
      expect(toolbar.querySelector('button[title="nav.logout"]')).toBeNull();

      await click(trigger);
      const panel = TestBed.inject(OverlayContainer).getContainerElement();
      expect(panel.querySelector('.account-details strong')?.textContent?.trim()).toBe(expected);
      expect(panel.querySelector('.account-details span')?.textContent?.trim()).toBe('ada@example.com');
      expect(panel.querySelector('a')?.getAttribute('href')).toBe('/profile');

      await click(toolbar.querySelector('.lang-switcher-btn button'));
      httpMock.expectOne('/assets/i18n/da.json').flush({});
      await fixture.whenStable();
      expect(component.translationService.currentLang()).toBe('da');
      expect(toolbar.querySelector('.lang-switcher-btn img')?.getAttribute('src')).toBe('/assets/img/flag_dk.svg');

      await click(trigger);
      await click(menuItem('nav.logout'));
      expect(TestBed.inject(Router).url).toBe('/login');
      expect(toolbar.querySelector('.account-trigger')).toBeNull();
      expect(toolbar.querySelector('.lang-switcher-btn')).not.toBeNull();
    },
  );
});
