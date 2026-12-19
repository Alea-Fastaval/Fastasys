import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { describe, beforeEach, afterEach, it, expect, vi } from 'vitest';
import { AuthService } from '@shared/services';
import { ParticipantRow } from '@shared/types';
import { Notifications } from '@shared/components';
import { ParticipantsComponent } from './participants';

const rows: ParticipantRow[] = Array.from({ length: 30 }, (_, i) => ({
  id: i + 1,
  name: i === 0 ? 'Anna Hansen' : `Deltager ${i + 1}`,
  values: {
    city: i % 2 === 0 ? 'Aarhus' : 'Odense',
    adminNote: '',
    ...(i === 0 ? { email: 'anna@example.com', nickname: 'Terningen', phoneNumber: '+45 12 23 34 56' } : {}),
  },
}));

const lookupColumns = ['email', 'nickname', 'phoneNumber'];
const defaultColumns = ['category', ...lookupColumns];

describe('ParticipantsComponent (the previous system deltager/visalle and search_result)', () => {
  let httpMock: HttpTestingController;
  let canEdit: boolean;

  beforeEach(async () => {
    canEdit = true;
    await TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'participants', component: ParticipantsComponent }]),
      ],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    vi.spyOn(TestBed.inject(AuthService), 'hasPrivilege').mockImplementation(() => canEdit);
  });

  afterEach(() => {
    httpMock.verify();
  });

  // Lets the page fetch, remove unknown values from the URL and show the result
  const settle = async (harness: RouterTestingHarness) => {
    harness.detectChanges();
    await harness.fixture.whenStable();
    harness.detectChanges();
  };

  const search = () => httpMock.expectOne('/api/participants/search');

  const open = async (url: string) => {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl(url, ParticipantsComponent);
    await settle(harness);
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    return { harness, component, element: harness.routeNativeElement as HTMLElement };
  };

  const answer = async (harness: RouterTestingHarness, req: TestRequest, data = rows) => {
    req.flush({ directId: null, rows: data });
    await settle(harness);
  };

  it('lists everyone 25 at a time with links to the participant', async () => {
    const { harness, element, component } = await open('/participants');
    const req = search();
    expect(req.request.body).toEqual({ steps: [], columns: defaultColumns });
    await answer(harness, req);

    expect(element.querySelectorAll('tbody tr').length).toBe(25);
    expect(element.querySelector('app-table')).not.toBeNull();
    expect(element.querySelector('th[scope="row"]')?.textContent).toContain('Terningen');
    expect(element.querySelector('tbody a')?.getAttribute('href')).toBe('/participants/1');
    expect(element.querySelector('h1')?.textContent).toContain('participants.allParticipants');

    component.goTo(1);
    await settle(harness);
    expect(element.querySelectorAll('tbody tr').length).toBe(5);
  });

  it('reads the searches and the columns from the URL', async () => {
    const steps = encodeURIComponent('[{"quick":"anna"}]');
    const { harness, element } = await open(`/participants?search=${steps}&columns=city`);
    const req = search();
    expect(req.request.body).toEqual({
      steps: [{ quick: 'anna', criteria: null, logic: 'And', combination: 'New' }],
      columns: ['city', ...lookupColumns],
    });
    await answer(harness, req, rows.slice(0, 1));

    expect(element.querySelector('h1')?.textContent).toContain('participants.list.searchTitle');
    expect(element.querySelector('.reset-search strong')?.textContent).toBe('anna');
    expect(element.querySelector('tbody tr')?.textContent).toContain('Aarhus');
  });

  it('opens the search form from the navigation link', async () => {
    const { harness, component } = await open('/participants?showSearch=true');
    httpMock.expectOne('/api/participants/options').flush({ categories: [], organizerAreas: [], ticketTypes: [] });
    await answer(harness, search());

    expect(document.querySelector('app-participant-search-form')).not.toBeNull();
    component.toggleSearch();
    await settle(harness);
    expect(TestBed.inject(Router).url).toBe('/participants');
    expect(document.querySelector('app-participant-search-form')).toBeNull();
  });

  it('does not silently widen a retired search bookmark and runs an explicit replacement', async () => {
    const encoded = encodeURIComponent('[{"criteria":{"game":"Old scenario"},"logic":"And","combination":"New"}]');
    const { harness, element, component } = await open('/participants?search=' + encoded);
    httpMock.expectNone('/api/participants/search');
    expect(element.querySelector('[role=alert]')?.textContent).toContain('participants.search.retiredOwnGame');
    expect(element.querySelector('app-table')).toBeNull();

    component.search({ criteria: { activityId: 7 }, logic: 'And', combination: 'New' });
    await settle(harness);
    httpMock.expectOne('/api/participants/options').flush({
      categories: [],
      organizerAreas: [],
      ticketTypes: [],
      activities: [{ id: 7, title: 'Testaktivitet', titleEnglish: 'Test activity' }],
    });
    const req = search();
    expect(req.request.body.steps).toEqual([
      { quick: null, criteria: { activityId: 7 }, logic: 'And', combination: 'New' },
    ]);
    await answer(harness, req, rows.slice(0, 1));
    expect(element.querySelector('.applied-filter')?.textContent).toContain('Testaktivitet');
    expect(element.querySelector('tbody tr')?.textContent).toContain('Anna Hansen');
  });

  it('filters the rows on the full name (fixed)', async () => {
    const { harness, element } = await open('/participants?filter=anna%20hansen');
    await answer(harness, search());

    expect(element.querySelectorAll('tbody tr').length).toBe(1);
  });

  it('clears the lookup and returns keyboard focus to it without changing advanced search', async () => {
    const steps = encodeURIComponent('[{"quick":"hansen"}]');
    const { harness, element } = await open(`/participants?search=${steps}&filter=anna`);
    await answer(harness, search());

    const field = element.querySelector<HTMLInputElement>('#participant-filter');
    expect(field?.value).toBe('anna');
    const clear = element.querySelector<HTMLButtonElement>('[aria-label="participants.list.resetFilter"]');
    expect(clear).not.toBeNull();
    clear?.click();
    await settle(harness);

    expect(field?.value).toBe('');
    expect(TestBed.inject(Router).url).not.toContain('filter=');
    httpMock.expectNone('/api/participants/search');
    expect(document.activeElement).toBe(field);
    expect(element.querySelector('.reset-search strong')?.textContent).toBe('hansen');
    expect(element.querySelectorAll('tbody tr')).toHaveLength(25);
  });

  it.each(['hansen anna', 'terningen', 'anna@example.com', '+45 12-23-34-56', '#1'])(
    'finds %s without needing to show a matching column',
    async term => {
      const { harness, element } = await open(`/participants?columns=&filter=${encodeURIComponent(term)}`);
      const req = search();
      expect(req.request.body.columns).toEqual(lookupColumns);
      await answer(harness, req);

      expect(element.querySelectorAll('thead th')).toHaveLength(2);
      expect(element.querySelectorAll('tbody tr:not(.ant-table-placeholder)')).toHaveLength(1);
      expect(element.querySelector('tbody th[scope="row"]')?.textContent).toContain('Anna Hansen');
    },
  );

  it('filters locally when someone types an email or phone number and never puts either in the URL', async () => {
    const { harness, element } = await open('/participants?columns=');
    await answer(harness, search());

    const field = element.querySelector<HTMLInputElement>('#participant-filter');
    if (!field) throw new Error('Missing participant lookup input');
    for (const lookup of ['anna@example.com', '+45 12 23 34 56']) {
      field.value = lookup;
      field.dispatchEvent(new Event('input'));
      await settle(harness);
      expect(element.querySelectorAll('tbody tr')).toHaveLength(1);
      expect(element.querySelector('tbody th[scope="row"]')?.textContent).toContain('Anna Hansen');
      expect(TestBed.inject(Router).url).toBe('/participants?columns=');
      httpMock.expectNone('/api/participants/search');
    }
  });

  it('filters the column picker, toggles visible columns, and can hide both default columns', async () => {
    const { harness, element, component } = await open('/participants');
    await answer(harness, search());

    element.querySelector<HTMLButtonElement>('.more-columns button')?.click();
    await settle(harness);
    const field = element.querySelector<HTMLInputElement>('.column-filter input');
    expect(field).not.toBeNull();
    if (!field) throw new Error('Missing column filter input');
    field.value = 'email';
    field.dispatchEvent(new Event('input'));
    await settle(harness);
    expect(element.querySelectorAll('.available-columns app-checkbox')).toHaveLength(1);
    const email = element.querySelector<HTMLInputElement>('.available-columns input[type=checkbox]');
    expect(email?.checked).toBe(true);
    email?.click();
    await settle(harness);
    expect(component.columns()).toEqual(['category']);
    httpMock.expectNone('/api/participants/search'); // Email is still looked up, but is no longer a visible column.

    component.toggleColumn('category');
    await settle(harness);
    await answer(harness, search());
    expect(component.columns()).toEqual([]);
    expect(TestBed.inject(Router).url).toBe('/participants?columns=');
  });

  it('uses the sorted column for aria-sort and restores ID ordering when that column is hidden', async () => {
    const { harness, element, component } = await open('/participants?columns=city&sort=city&dir=asc');
    await answer(harness, search());
    const city = element.querySelector<HTMLElement>('th[aria-sort="ascending"]');
    expect(city?.textContent).toContain('participants.listColumns.city');
    expect(element.querySelector('tbody td')?.textContent?.trim()).toBe('2');
    city?.querySelector('button')?.click();
    await settle(harness);
    expect(element.querySelector('th[aria-sort="descending"]')?.textContent).toContain('participants.listColumns.city');
    expect(element.querySelector('tbody td')?.textContent?.trim()).toBe('1');

    component.toggleColumn('city');
    await settle(harness);
    await answer(harness, search());
    expect(element.querySelector('th[aria-sort="ascending"]')?.textContent).toContain('participants.columns.id');
  });

  it('adds and removes columns through the URL', async () => {
    const { harness, component } = await open('/participants');
    await answer(harness, search());

    component.toggleColumn('city');
    await settle(harness);
    expect(TestBed.inject(Router).url).toBe('/participants?columns=category,email,city');
    const withCity = search();
    expect(withCity.request.body.columns).toEqual(['category', 'city', ...lookupColumns]);
    await answer(harness, withCity);

    component.resetColumns();
    await settle(harness);
    expect(TestBed.inject(Router).url).toBe('/participants');
    await answer(harness, search());
  });

  it('starts a new search, or combines it with the searches so far', async () => {
    const { harness, component } = await open('/participants');
    await answer(harness, search());

    component.search({ criteria: { city: 'Aarhus' }, logic: 'And', combination: 'New' });
    await settle(harness);
    const first = search();
    expect(first.request.body.steps).toEqual([
      { quick: null, criteria: { city: 'Aarhus' }, logic: 'And', combination: 'New' },
    ]);
    // The column of the field searched on is added
    expect(first.request.body.columns).toEqual(['category', 'city', ...lookupColumns]);
    await answer(harness, first);

    component.search({ criteria: { firstName: 'Anna' }, logic: 'Or', combination: 'Intersection' });
    await settle(harness);
    const second = search();
    expect(second.request.body.steps.length).toBe(2);
    expect(second.request.body.columns).toEqual(['category', 'city', 'email', 'firstName', 'nickname', 'phoneNumber']);
    await answer(harness, second);

    component.resetSearch();
    await settle(harness);
    expect(search().request.body.steps).toEqual([]);
  });

  it('does not offer the notes to users who may only view participants', async () => {
    canEdit = false;
    const { harness, component } = await open('/participants?columns=city,adminNote');
    const req = search();
    expect(req.request.body.columns).toEqual(['city', ...lookupColumns]);
    await answer(harness, req);

    expect(component.availableColumns().some(c => c.column === 'adminNote')).toBe(false);
  });

  it('links participant editors to the ID card templates', async () => {
    const { harness, element } = await open('/participants');
    await answer(harness, search());

    expect(element.querySelector('app-button.id-card-templates a')?.getAttribute('href')).toBe('/id-card-templates');
  });

  it('does not link users who may only view participants to the ID card templates', async () => {
    canEdit = false;
    const { harness, element } = await open('/participants');
    await answer(harness, search());

    expect(element.querySelector('app-button.id-card-templates a')).toBeNull();
  });

  it('removes a search it does not understand from the URL and says so', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const { harness, component } = await open('/participants?search=nonsense');
    // Before and after the unknown value is removed, the page asks for everyone
    httpMock.match('/api/participants/search').forEach(req => req.flush({ directId: null, rows }));
    await settle(harness);

    expect(TestBed.inject(Router).url).toBe('/participants');
    expect(component.unknownQueryValues()).toBe('search=nonsense');
  });

  it('does not replay a notification after navigation', async () => {
    const show = vi.spyOn(TestBed.inject(Notifications), 'showTranslated').mockImplementation(() => undefined);
    const { harness, element } = await open('/participants');
    await answer(harness, search());

    expect(element.querySelector('app-notification')).toBeNull();
    expect(show).not.toHaveBeenCalled();
  });
});
