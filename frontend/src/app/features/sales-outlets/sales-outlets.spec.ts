import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { AuthService, TranslationService } from '@shared/services';
import { BehaviorSubject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SalesOutletsComponent } from './sales-outlets';
import { OutletProduct, SalesOutlet } from './sales-outlet.types';

const base = '/api/sales-outlets';
const kiosk: SalesOutlet = {
  id: 1,
  name: 'Kiosk',
  description: 'Central',
  isActive: true,
  canManageProducts: false,
  canManageMembers: false,
};
const bar: SalesOutlet = { ...kiosk, id: 2, name: 'Bar', description: 'North', canManageProducts: true };
const chips: OutletProduct = {
  id: 22,
  outletId: 1,
  name: 'Chips',
  sku: 'SKU42',
  description: 'Salt',
  category: 'Snacks',
  price: 12.5,
  stock: null,
  isActive: true,
};
const nuts: OutletProduct = { ...chips, id: 23, name: 'Nuts', sku: 'ZERO', stock: 0 };
const adminBar: SalesOutlet = { ...bar, canManageMembers: true };

describe('Sales outlets hub', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<SalesOutletsComponent>;
  let query: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  const role = signal<string[]>([]);

  beforeEach(() => {
    role.set([]);
    query = new BehaviorSubject(convertToParamMap({}));
    TestBed.configureTestingModule({
      imports: [SalesOutletsComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { queryParamMap: query } },
        { provide: AuthService, useValue: { currentUser: () => ({ roles: role() }) } },
        {
          provide: TranslationService,
          useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const dom = () => fixture.nativeElement as HTMLElement;
  const dialog = () => {
    const element = dom().querySelector('dialog');
    if (!element) throw new Error('Expected editor');
    return element;
  };
  const button = (label: string, scope: ParentNode = dom()) => {
    const element = [...scope.querySelectorAll('button')].find(
      element => element.getAttribute('aria-label') === label || element.textContent?.trim() === label,
    );
    expect(element).toBeTruthy();
    element?.click();
    fixture.detectChanges();
  };
  const fill = (selector: string, value: string) => {
    const element = dom().querySelector<HTMLInputElement>(selector);
    if (!element) throw new Error('Expected form control: ' + selector);
    element.value = value;
    element.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };
  const submit = () => {
    dialog()
      .querySelector('form')
      ?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    fixture.detectChanges();
  };

  function render(outlets: SalesOutlet[]) {
    fixture = TestBed.createComponent(SalesOutletsComponent);
    fixture.detectChanges();
    dialog().showModal = vi.fn(() => dialog().setAttribute('open', ''));
    dialog().close = vi.fn(() => {
      dialog().removeAttribute('open');
      dialog().dispatchEvent(new Event('close'));
    });
    http.expectOne({ method: 'GET', url: base }).flush(outlets);
    fixture.detectChanges();
  }

  it('does not request unlisted outlet IDs from a copied URL or expose unrelated details', () => {
    query.next(convertToParamMap({ outlet: '999', view: 'members' }));
    render([kiosk]);
    http.expectOne({ method: 'GET', url: base + '/1/products' }).flush([chips, nuts]);
    fixture.detectChanges();
    expect(dom().querySelector('#outlet-context-heading')?.textContent).toContain('Kiosk');
    expect(dom().textContent).not.toContain('salesOutlets.members');
    expect(dom().textContent).not.toContain('salesOutlets.newProduct');
    expect(dom().textContent).not.toContain('salesOutlets.newOutlet');
    expect(dom().querySelector('tbody')?.textContent).toContain('salesOutlets.stockUnknown');
    const rows = dom().querySelectorAll('tbody tr');
    expect(rows[1].querySelectorAll('td')[2].textContent).toContain('0');
    http.expectNone(request => request.url.includes('999') || request.url.includes('/api/shop/'));
  });

  it('gives a neutral empty state when an account is not assigned to an outlet', () => {
    render([]);
    expect(dom().textContent).toContain('salesOutlets.noAccessHint');
    http.expectNone(request => request.url.startsWith(base + '/'));
  });

  it('cancels the previous outlet request and clears its search and archived toggle', () => {
    query.next(convertToParamMap({ outlet: '2' }));
    render([kiosk, bar]);
    const old = http.expectOne(base + '/2/products');
    query.next(convertToParamMap({ outlet: '1' }));
    expect(old.cancelled).toBe(true);
    http.expectOne(base + '/1/products').flush([chips]);
    fixture.detectChanges();
    expect(dom().querySelector('#outlet-context-heading')?.textContent).toContain('Kiosk');
    expect(dom().querySelector('tbody')?.textContent).toContain('Chips');
    expect(dom().textContent).not.toContain('salesOutlets.showArchived');
  });

  it('keeps unsaved input if a duplicate SKU is rejected; null distinguishes unrecorded opening stock', async () => {
    render([bar]);
    http.expectOne(base + '/2/products').flush([]);
    fixture.detectChanges();
    button('salesOutlets.newProduct');
    await fixture.whenStable();
    fill('input[name=productName]', 'Coffee');
    fill('input[name=sku]', ' COF ');
    fill('input[name=price]', '15.50');
    submit();
    const request = http.expectOne({ method: 'POST', url: base + '/2/products' });
    expect(request.request.body).toEqual({
      name: 'Coffee',
      sku: 'COF',
      description: '',
      category: '',
      price: 15.5,
      stock: null,
    });
    request.flush({ code: 'duplicate_sku' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(dialog().querySelector('[role=alert]')?.textContent).toContain('salesOutlets.duplicateSku');
    expect(dialog().querySelector<HTMLInputElement>('input[name=productName]')?.value).toBe('Coffee');
  });

  it('loads minimal membership data only at a permitted outlet and changes the correct user role', async () => {
    role.set(['Admin']);
    query.next(convertToParamMap({ outlet: '2', view: 'members' }));
    render([kiosk, adminBar]);
    const alice = { userId: 7, username: 'test-one', displayName: 'Synthetic One', role: 'Viewer' };
    http.expectOne(base + '/2/members').flush([alice]);
    http
      .expectOne(base + '/2/member-candidates')
      .flush([{ userId: 8, username: 'test-two', displayName: 'Synthetic Two' }]);
    fixture.detectChanges();
    expect(dom().textContent).toContain('Synthetic One');
    button('common.edit: test-one');
    await fixture.whenStable();
    const roleInput = dialog().querySelector<HTMLSelectElement>('app-select[name=role] select');
    if (!roleInput) throw new Error('Expected role selection');
    roleInput.value = 'Manager';
    roleInput.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    submit();
    const roleRequest = http.expectOne({ method: 'PUT', url: base + '/2/members/7' });
    expect(roleRequest.request.body).toEqual({ role: 'Manager' });
    roleRequest.flush({ ...alice, role: 'Manager' });
    http.expectOne(base + '/2/members').flush([{ ...alice, role: 'Manager' }]);
    http.expectOne(base + '/2/member-candidates').flush([]);
    fixture.detectChanges();
    expect(dom().querySelector('.member-list')?.textContent).toContain('salesOutlets.role.Manager');
    expect(dom().querySelector('.member-list')?.textContent).not.toContain('salesOutlets.role.Viewer');
    expect(dialog().hasAttribute('open')).toBe(false);
  });
});
