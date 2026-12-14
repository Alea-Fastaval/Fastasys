import { selectLabel } from '@shared/components/select/select.testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, ParamMap, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { TicketType } from '@shared/types';
import { AuthService } from '@shared/services';
import { TicketFlashService } from '../ticket-flash.service';
import { TicketTypeFormComponent } from '../ticket-type-form/ticket-type-form';
import { TicketTypesComponent } from './ticket-types';

const api = '/api/ticket-types';
const categoriesApi = '/api/ticket-categories';
const type = (overrides: Partial<TicketType> = {}): TicketType => ({
  id: 1,
  name: 'Festival',
  price: 300,
  day: '2027-03-24',
  kind: 'Entrance',
  isAllConvention: true,
  ageGroup: 'All',
  isForAleaMembers: false,
  isForOrganizers: false,
  isFastaFamily: false,
  isOfferedInSignup: true,
  soldCount: 0,
  ...overrides,
});

describe('TicketTypesComponent', () => {
  let http: HttpTestingController;
  let query: BehaviorSubject<ParamMap>;

  beforeEach(async () => {
    query = new BehaviorSubject(convertToParamMap({}));
    await TestBed.configureTestingModule({
      imports: [TicketTypesComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            queryParamMap: query.asObservable(),
            snapshot: {
              get queryParamMap() {
                return query.value;
              },
              paramMap: convertToParamMap({}),
            },
          },
        },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const render = (privileges: string[], rows: TicketType[] | null, categories: unknown[] = []) => {
    TestBed.inject(AuthService).currentUser.set({
      id: 1,
      username: 'info',
      email: '',
      firstName: '',
      lastName: '',
      roles: [],
      privileges,
    });
    const fixture = TestBed.createComponent(TicketTypesComponent);
    fixture.detectChanges();
    http.match(req => /\/assets\/i18n\/(da|en)\.json$/.test(req.url)).forEach(request => request.flush({}));
    http.expectOne(categoriesApi).flush(categories);
    const request = http.expectOne(api);
    if (rows) request.flush(rows);
    else request.flush({}, { status: 500, statusText: 'Server error' });
    fixture.detectChanges();
    return fixture;
  };

  const el = (fixture: ReturnType<typeof render>) => fixture.nativeElement as HTMLElement;
  const click = (fixture: ReturnType<typeof render>, selector: string) => {
    const button = el(fixture).querySelector<HTMLButtonElement>(selector);
    if (!button) throw Error('No button ' + selector);
    button.click();
    fixture.detectChanges();
  };
  const filter = (fixture: ReturnType<typeof render>, selector: string, value: string) => {
    const input = el(fixture).querySelector<HTMLElement>(selector);
    if (!input) throw Error('No filter ' + selector);
    if (input.tagName === 'APP-SELECT') {
      selectLabel(fixture, input, value);
      return;
    }
    if (!(input instanceof HTMLInputElement)) throw Error('Expected an input filter');
    input.value = value;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
  };

  const dates = () =>
    http.expectOne('/api/signup/status').flush({ conventionStart: '2027-03-24', conventionEnd: '2027-03-28' });
  const form = (fixture: ReturnType<typeof render>): TicketTypeFormComponent =>
    fixture.debugElement.query(By.directive(TicketTypeFormComponent)).injector.get(TicketTypeFormComponent);
  const row = (fixture: ReturnType<typeof render>, id: number) =>
    el(fixture).querySelector('.ticket-row[data-id="' + id + '"]');

  it('keeps duplicate-name/date variants distinct and calculates one set of totals from the list', () => {
    const fixture = render(
      ['entrance_view'],
      [
        type({ id: 3, day: '2027-03-25', isAllConvention: false, price: 75, soldCount: 12 }),
        type({ id: 5, day: '2027-03-25', isAllConvention: false, price: 80, soldCount: 0 }),
        type({ soldCount: 4 }),
        type({ id: 8, name: 'Bed', kind: 'Sleeping', soldCount: 7 }),
        type({ id: 9, name: 'Alea', kind: 'AleaMembership', soldCount: 3 }),
      ],
    );
    const ui = el(fixture);
    expect(ui.querySelectorAll('.ticket-catalog thead')).toHaveLength(1);
    expect(ui.querySelectorAll('.group-heading')).toHaveLength(3);
    expect(ui.querySelectorAll('.ticket-catalog tbody:first-of-type .ticket-row')).toHaveLength(3);
    expect(row(fixture, 5)?.querySelector('.variant-identity')?.textContent?.trim()).toBe('Festival');
    expect(row(fixture, 5)?.querySelector('.variant-price')?.textContent?.trim()).toContain('80 DKK');
    expect(row(fixture, 5)?.querySelector('.variant-sold')?.textContent?.trim()).toMatch(/0$/);
    expect(row(fixture, 1)?.textContent).toContain('tickets.partout');
    expect(row(fixture, 9)?.textContent).toContain('tickets.workspace.noDay');
    expect(fixture.componentInstance.stats()).toEqual({ total: 26, entrance: 16, sleeping: 7, donations: 0, other: 3 });
    expect(ui.querySelector('.new-ticket, .edit-ticket, .delete-ticket, .category-tab')).toBeNull();
    http.expectNone(api + '/stats');
  });

  it('filters names, types and signup status without changing the overall totals', () => {
    const fixture = render(
      ['entrance_view'],
      [
        type({ id: 1, name: 'Fælles festival', soldCount: 6 }),
        type({ id: 2, name: 'Fælles festival', kind: 'Sleeping', isOfferedInSignup: false, soldCount: 7 }),
        type({ id: 3, name: 'Extras', kind: 'Other', isOfferedInSignup: false, soldCount: 5 }),
      ],
    );
    filter(fixture, 'input[type=search]', 'fælles');
    expect(el(fixture).querySelectorAll('.ticket-row')).toHaveLength(2);
    filter(fixture, '.filters app-select', 'tickets.kinds.Sleeping');
    expect(row(fixture, 2)).not.toBeNull();
    expect(row(fixture, 1)).toBeNull();
    filter(fixture, '.filters label:nth-child(3) app-select', 'tickets.workspace.offered');
    expect(el(fixture).textContent).toContain('tickets.workspace.noMatches');
    click(fixture, '.filters app-button button');
    expect(el(fixture).querySelectorAll('.ticket-row')).toHaveLength(3);
    expect(fixture.componentInstance.stats().total).toBe(18);
  });

  it('summarizes 30 donation tiers in two rows and keeps them out of ticket totals', () => {
    const donations = (['RichUncle', 'SecretUncle'] as const).flatMap((kind, group) =>
      Array.from({ length: 15 }, (_, index) =>
        type({
          id: 100 + group * 15 + index,
          name: kind + ' – ' + (1500 - index * 100),
          kind,
          price: 1500 - index * 100,
          isOfferedInSignup: index % 2 === 0,
          soldCount: index === 10 ? 2 : 0,
        }),
      ),
    );
    const fixture = render(['entrance_view'], [type({ soldCount: 6 }), ...donations]);
    const summaries = el(fixture).querySelectorAll('.donation-summary');
    expect(summaries).toHaveLength(2);
    expect(el(fixture).querySelectorAll('.donation-variant')).toHaveLength(0);
    expect(summaries[0].querySelector('button')?.getAttribute('aria-expanded')).toBe('false');
    expect(fixture.componentInstance.stats()).toEqual({ total: 6, entrance: 6, sleeping: 0, donations: 4, other: 0 });
    expect(fixture.componentInstance.catalog().donations[0]).toMatchObject({
      min: 100,
      max: 1500,
      sold: 2,
      offered: 8,
    });

    click(fixture, '[data-donation-kind=RichUncle] button');
    expect(summaries[0].querySelector('button')?.getAttribute('aria-expanded')).toBe('true');
    expect(el(fixture).querySelectorAll('.donation-variant')).toHaveLength(15);
    expect([...el(fixture).querySelectorAll('.donation-variant')].map(tr => tr.getAttribute('data-id'))).toEqual(
      Array.from({ length: 15 }, (_, index) => String(114 - index)),
    );
    click(fixture, '[data-donation-kind=RichUncle] button');
    expect(row(fixture, 110)).toBeNull();

    filter(fixture, 'input[type=search]', '500');
    expect(el(fixture).querySelectorAll('.donation-variant')).toHaveLength(2);
    expect(row(fixture, 110)?.querySelector('.variant-price')?.textContent).toContain('500 DKK');
    expect(row(fixture, 125)?.querySelector('.view-ticket button')?.getAttribute('aria-label')).not.toBeNull();
    expect(row(fixture, 100)).toBeNull();
    filter(fixture, '.filters label:nth-child(3) app-select', 'tickets.workspace.notOffered');
    expect(el(fixture).textContent).toContain('tickets.workspace.noMatches');
    expect(fixture.componentInstance.stats().donations).toBe(4);
  });

  it('folds each main group independently and preserves nested donation disclosure', () => {
    const fixture = render(
      ['entrance_view'],
      [
        type({ id: 1 }),
        type({ id: 2, kind: 'Sleeping', name: 'Seng' }),
        type({ id: 3, kind: 'RichUncle', price: 500, name: 'Rig onkel 500' }),
        type({ id: 4, kind: 'SecretUncle', price: 100, name: 'Hemmelig onkel 100' }),
        type({ id: 5, kind: 'Other', name: 'Gebyr' }),
      ],
    );
    const section = (key: string) => '[data-section="' + key + '"] button';
    click(fixture, '[data-donation-kind=RichUncle] button');
    expect(row(fixture, 3)).not.toBeNull();
    for (const [key, id] of [
      ['entrance', 1],
      ['sleeping', 2],
      ['donations', 3],
      ['other', 5],
    ] as const) {
      click(fixture, section(key));
      expect(el(fixture).querySelector(section(key))?.getAttribute('aria-expanded')).toBe('false');
      expect(row(fixture, id)).toBeNull();
      click(fixture, section(key));
      expect(el(fixture).querySelector(section(key))?.getAttribute('aria-expanded')).toBe('true');
      expect(row(fixture, id)).not.toBeNull();
    }

    click(fixture, section('donations'));
    filter(fixture, 'input[type=search]', '500');
    expect(row(fixture, 3)).not.toBeNull();
    expect(row(fixture, 4)).toBeNull();
    click(fixture, '[data-donation-kind=RichUncle] button');
    expect(row(fixture, 3)).toBeNull();
    filter(fixture, 'input[type=search]', '');
    expect(el(fixture).querySelector(section('donations'))?.getAttribute('aria-expanded')).toBe('false');
    click(fixture, section('donations'));
    expect(row(fixture, 3)).not.toBeNull();
  });

  it('sorts non-donation variants by numeric price or sold count', () => {
    const fixture = render(
      ['entrance_view'],
      [
        type({ id: 1, name: 'A', price: 1000, soldCount: 3 }),
        type({ id: 2, name: 'B', price: 90, soldCount: 1 }),
        type({ id: 3, name: 'C', kind: 'Junior', price: 0, soldCount: 8 }),
      ],
    );
    const ids = () => [...el(fixture).querySelectorAll('.ticket-row')].map(node => node.getAttribute('data-id'));
    expect(ids()).toEqual(['1', '2', '3']);
    filter(fixture, '.filters label:nth-child(4) app-select', 'tickets.workspace.sortPrice');
    expect(ids()).toEqual(['3', '2', '1']);
    filter(fixture, '.filters label:nth-child(4) app-select', 'tickets.workspace.sortSold');
    expect(ids()).toEqual(['3', '1', '2']);
  });

  it('allows a viewer to read eligibility but downgrades old edit bookmarks to details', () => {
    query.next(convertToParamMap({ ticketAction: 'edit', ticket: '1' }));
    const fixture = render(
      ['entrance_view'],
      [type({ kind: 'Sleeping', isFastaFamily: true, isForAleaMembers: true })],
    );
    const dialog = el(fixture).querySelector('dialog');
    expect(fixture.componentInstance.panel()).toEqual({ mode: 'view', id: 1 });
    expect(dialog?.textContent).toContain('tickets.fields.isFastaFamily');
    expect(dialog?.textContent).toContain('tickets.fields.isForAleaMembers');
    expect(dialog?.querySelector('app-ticket-type-form, .panel-actions')).toBeNull();
    http.expectNone('/api/signup/status');
  });

  it('creates and edits in the same workspace and refreshes the counts after each write', () => {
    const fixture = render(['entrance_edit'], []);
    click(fixture, '.new-ticket button');
    dates();
    const create = form(fixture);
    const createValues = create.form();
    if (!createValues) throw Error('No create form');
    Object.assign(createValues, { name: 'Fictional ticket', price: 100, kind: 'Entrance', isAllConvention: true });
    create.submit();
    const write = http.expectOne({ method: 'POST', url: api });
    expect(write.request.body).toMatchObject({ name: 'Fictional ticket', price: 100, day: null });
    const created = type({ id: 4, name: 'Fictional ticket', price: 100 });
    write.flush(created);
    http.expectOne({ method: 'GET', url: api }).flush([created]);
    fixture.detectChanges();
    expect(el(fixture).querySelector('dialog')?.open).toBe(false);

    click(fixture, '.edit-ticket button');
    dates();
    const edit = form(fixture);
    expect(edit.form()?.name).toBe(created.name);
    const editValues = edit.form();
    if (!editValues) throw Error('No edit form');
    Object.assign(editValues, { price: 110, isOfferedInSignup: false });
    edit.submit();
    const update = http.expectOne({ method: 'PUT', url: api + '/4' });
    expect(update.request.body).toMatchObject({ price: 110, isOfferedInSignup: false });
    const changed = { ...created, price: 110, isOfferedInSignup: false, soldCount: 5 };
    update.flush(changed);
    http.expectOne(api).flush([changed]);
    fixture.detectChanges();
    expect(row(fixture, 4)?.textContent).toContain('110 DKK');
    expect(row(fixture, 4)?.textContent).toContain('tickets.workspace.notOffered');
    expect(fixture.componentInstance.stats().total).toBe(5);
  });

  it('asks before deleting, keeps the zero-sold assigned record, and refreshes after a successful delete', () => {
    const fixture = render(
      ['entrance_edit'],
      [type({ name: 'Assigned', soldCount: 0 }), type({ id: 2, name: 'Unused' })],
    );
    click(fixture, '[data-id="1"] .delete-ticket button');
    http.expectNone({ method: 'DELETE', url: api + '/1' });
    click(fixture, '.confirm-delete button');
    http
      .expectOne({ method: 'DELETE', url: api + '/1' })
      .flush({ reason: 'inUse' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(el(fixture).querySelector('dialog')?.textContent).toContain('tickets.messages.deleteInUse');
    expect(row(fixture, 1)).not.toBeNull();

    click(fixture, '.close-panel button');
    click(fixture, '[data-id="2"] .delete-ticket button');
    click(fixture, '.confirm-delete button');
    http.expectOne({ method: 'DELETE', url: api + '/2' }).flush({});
    http.expectOne(api).flush([type({ name: 'Assigned' })]);
    fixture.detectChanges();
    expect(row(fixture, 2)).toBeNull();
    expect(el(fixture).querySelector('dialog')?.open).toBe(false);
  });

  it('has a separate management tab and archives a category in use without sending a delete', () => {
    const category = { id: 8, nameDa: 'Velkomstpakke', nameEn: 'Welcome pack', isArchived: false, ticketCount: 1 };
    const fixture = render(['entrance_edit'], [type({ kind: 'Other', ticketCategoryId: 8 })], [category]);
    click(fixture, '.category-tab button');
    expect(el(fixture).querySelector('.ticket-catalog')).toBeNull();
    const dialog = el(fixture).querySelector<HTMLDialogElement>('app-ticket-categories dialog');
    if (!dialog) throw Error('Category confirmation dialog missing');
    // jsdom does not implement native modal visibility.
    dialog.showModal = () => dialog.setAttribute('open', '');
    dialog.close = () => dialog.removeAttribute('open');
    fixture.debugElement.query(By.css('.delete-category')).triggerEventHandler('click');
    fixture.detectChanges();
    expect(dialog.textContent).toContain('tickets.categories.inUse');
    expect(dialog?.textContent).not.toContain('tickets.buttons.delete');
    const archive = [...(dialog?.querySelectorAll('button') ?? [])].find(button =>
      button.textContent?.includes('tickets.categories.archive'),
    );
    expect(archive).toBeDefined();
    archive?.click();
    http.expectNone({ method: 'DELETE', url: categoriesApi + '/8' });
    const updated = { ...category, isArchived: true };
    http.expectOne({ method: 'PATCH', url: categoriesApi + '/8/archive' }).flush(updated);
    http.expectOne(categoriesApi).flush([updated]);
    fixture.detectChanges();
    expect(el(fixture).querySelector('[data-category-id="8"]')?.textContent).toContain('tickets.categories.archived');
    expect(dialog?.open).toBe(false);
  });

  it('shows distinct empty, load failure and success states', () => {
    TestBed.inject(TicketFlashService).set('success', 'deleted');
    const empty = render(['entrance_view'], []);
    expect(el(empty).textContent).toContain('tickets.workspace.empty');
    expect(el(empty).textContent).toContain('tickets.messages.deleted');
    const broken = render(['entrance_view'], null);
    expect(el(broken).textContent).toContain('tickets.messages.loadFailed');
    click(broken, '[role=alert] button');
    http.expectOne(api).flush([]);
  });
});
