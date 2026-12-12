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

  const render = (privileges: string[], rows: TicketType[] | null) => {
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
    const input = el(fixture).querySelector<HTMLInputElement | HTMLSelectElement>(selector);
    if (!input) throw Error('No filter ' + selector);
    input.value = value;
    input.dispatchEvent(new Event(input.tagName === 'SELECT' ? 'change' : 'input', { bubbles: true }));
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
    expect(ui.querySelectorAll('.ticket-group')).toHaveLength(3);
    expect(ui.querySelectorAll('.ticket-group:first-of-type .ticket-row')).toHaveLength(3);
    expect(row(fixture, 5)?.querySelector('.variant-price dd')?.textContent?.trim()).toBe('80 DKK');
    expect(row(fixture, 5)?.querySelector('.variant-sold dd')?.textContent?.trim()).toBe('0');
    expect(row(fixture, 1)?.textContent).toContain('tickets.partout');
    expect(row(fixture, 9)?.textContent).toContain('tickets.workspace.noDay');
    expect(fixture.componentInstance.stats()).toEqual({ total: 26, entrance: 16, sleeping: 7, other: 3 });
    expect(ui.querySelector('.new-ticket, .edit-ticket, .delete-ticket')).toBeNull();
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
    filter(fixture, '.filters select:first-of-type', 'Sleeping');
    expect(row(fixture, 2)).not.toBeNull();
    expect(row(fixture, 1)).toBeNull();
    filter(fixture, '.filters label:nth-child(3) select', 'offered');
    expect(el(fixture).textContent).toContain('tickets.workspace.noMatches');
    click(fixture, '.filters app-button button');
    expect(el(fixture).querySelectorAll('.ticket-row')).toHaveLength(3);
    expect(fixture.componentInstance.stats().total).toBe(18);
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
