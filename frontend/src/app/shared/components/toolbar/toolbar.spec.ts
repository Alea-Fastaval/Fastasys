import { OverlayContainer } from '@angular/cdk/overlay';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import '@angular/compiler';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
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
    httpMock.verify();
    vi.unstubAllGlobals();
    localStorage.removeItem('fastasys.appearance');
    delete document.documentElement.dataset['appearance'];
  });

  const handleInit = () => {
    fixture.detectChanges();
    httpMock.expectOne('/assets/i18n/en.json').flush({});
  };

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
    expect(toolbar.querySelector('.fastival-badge')?.textContent?.trim()).toBe('nav.fastival2026');
  });

  it('switches appearance from the toolbar and saves the choice across app loads', async () => {
    handleInit();
    const toolbar: HTMLElement = fixture.nativeElement;
    const trigger = toolbar.querySelector<HTMLButtonElement>('.appearance-trigger button');
    await click(trigger);
    expect(menuItem('appearance.system')?.getAttribute('aria-checked')).toBe('true');
    await click(menuItem('appearance.dark'));
    expect(document.documentElement.dataset['appearance']).toBe('dark');
    expect(localStorage.getItem('fastasys.appearance')).toBe('dark');

    await click(trigger);
    expect(menuItem('appearance.dark')?.getAttribute('aria-checked')).toBe('true');
    await click(menuItem('appearance.light'));
    expect(document.documentElement.dataset['appearance']).toBe('light');
    expect(localStorage.getItem('fastasys.appearance')).toBe('light');

    await click(trigger);
    await click(menuItem('appearance.system'));
    expect(document.documentElement.dataset['appearance']).toBeUndefined();
    expect(localStorage.getItem('fastasys.appearance')).toBeNull();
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
      expect(form.querySelector('[nz-icon]')).not.toBeNull();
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
      const danish = menuItem('nav.danish');
      if (!danish) throw new Error('Expected the Danish language option');
      danish.click();
      httpMock.expectOne('/assets/i18n/da.json').flush({});
      await fixture.whenStable();
      expect(component.translationService.currentLang()).toBe('da');
      expect(toolbar.querySelector('.lang-switcher-btn button')?.textContent?.trim()).toBe('DA');

      await click(trigger);
      await click(menuItem('nav.logout'));
      expect(TestBed.inject(Router).url).toBe('/login');
      expect(toolbar.querySelector('.account-trigger')).toBeNull();
      expect(toolbar.querySelector('.lang-switcher-btn')).not.toBeNull();
    },
  );
});
