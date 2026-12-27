import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Select } from '@shared/components';
import { NzPaginationComponent } from 'ng-zorro-antd/pagination';
import { ActivatedRoute } from '@angular/router';
import { TranslationService } from '@shared/services';
import { afterEach, describe, expect, it } from 'vitest';
import { LogOverviewComponent } from './log-overview';

describe('LogOverviewComponent', () => {
  function render(audit: boolean) {
    TestBed.configureTestingModule({
      imports: [LogOverviewComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { data: { audit } } } },
        {
          provide: TranslationService,
          useValue: {
            translate: (key: string) =>
              new Map([
                ['log.target.room', 'Lokale'],
                ['log.auditChange', 'Ændring'],
                ['log.changedField.birthDate', 'Fødselsdato'],
                ['log.action.accountStatus', 'Kontostatus ændret'],
                ['log.operation.readRoom', 'Hent lokale'],
                ['log.http.404', 'Ikke fundet'],
              ]).get(key) ?? key,
            translations: () => ({}),
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(LogOverviewComponent);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    if (!audit) http.expectOne('/api/log/operations').flush(['Rooms.GetRoom', 'Participants.Get']);
    return { fixture, http, element: fixture.nativeElement as HTMLElement };
  }

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('uses the server total and requests the next diagnostics page', async () => {
    const { fixture, http, element } = render(false);
    const first = http.expectOne(request => request.url === '/api/log' && request.params.get('page') === '1');
    expect(first.request.params.get('logLevel')).toBe('3');
    first.flush({ items: [{ id: 1, dateTime: '2026-12-18T21:00:00Z', level: 4, message: 'HTTP 500' }], total: 26 });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(element.querySelector('tbody')?.textContent).toContain('HTTP 500');
    const next = element.querySelector<HTMLElement>('.ant-pagination-next button');
    expect(next).not.toBeNull();
    next?.click();
    await Promise.resolve();
    http
      .expectOne(request => request.url === '/api/log' && request.params.get('page') === '2')
      .flush({ items: [{ id: 2, dateTime: '2026-12-18T21:00:00Z', level: 4, message: 'Page two' }], total: 26 });
    fixture.detectChanges();
    await fixture.whenStable();
    const pagination = fixture.debugElement.query(By.directive(NzPaginationComponent));
    expect(pagination?.nativeElement.closest('app-table')).not.toBeNull();
    pagination.componentInstance.nzPageSizeChange.emit(10);
    await Promise.resolve();
    http
      .expectOne(request => request.url === '/api/log' && request.params.get('pageSize') === '10')
      .flush({ items: [], total: 26 });
  });

  it('shows a readable diagnostic and preserves its technical details', () => {
    const { fixture, http, element } = render(false);
    http
      .expectOne(request => request.url === '/api/log')
      .flush({
        items: [{ id: 1, dateTime: '2026-12-18T21:00:00Z', level: 3, message: 'Rooms.GetRoom · HTTP 404 · 34 ms' }],
        total: 1,
      });
    fixture.detectChanges();
    const text = element.querySelector('tbody')?.textContent;
    expect(text).toContain('Hent lokale: Ikke fundet.');
    expect(text).toContain('HTTP 404 · 34 ms');
    expect(text).not.toContain('Rooms.GetRoom');
  });

  it('presents the severity pill and sends the selected minimum in ascending order', () => {
    const { fixture, http, element } = render(false);
    http
      .expectOne(request => request.url === '/api/log')
      .flush({
        items: [{ id: 1, dateTime: '2026-12-18T21:00:00Z', level: 3, message: 'HTTP 400' }],
        total: 1,
      });
    fixture.detectChanges();

    expect(element.querySelector('app-badge .warning')?.textContent?.trim()).toBe('log.level3');
    expect(element.querySelector('.log-search-field app-icon')?.getAttribute('type')).toBe('search');
    const search = element.querySelector<HTMLInputElement>('input[type=search]');
    expect(search?.placeholder).toBe('log.searchPlaceholder');
    expect(search?.getAttribute('aria-label')).toBe('log.filter');
    expect(element.querySelector('.log-search-field label')).toBeNull();

    const level = fixture.debugElement
      .queryAll(By.directive(Select))
      .map(node => node.componentInstance as Select<number>)
      .find(select => select.inputId() === 'log-level');
    expect(level?.options().map(option => option.value)).toEqual([0, 1, 2, 3, 4, 5]);
    level?.valueChange.emit(4);
    http
      .expectOne(request => request.url === '/api/log' && request.params.get('logLevel') === '4')
      .flush({ items: [], total: 0 });
  });

  it('sends an audit action filter to the server and resets pagination', () => {
    const { fixture, http } = render(true);
    http.expectOne(request => request.url === '/api/log/audit').flush({ items: [], total: 0 });
    fixture.detectChanges();

    const eventSelect = fixture.debugElement
      .queryAll(By.directive(Select))
      .map(element => element.componentInstance as Select<string>)
      .find(select => select.inputId() === 'log-action');
    expect(eventSelect).toBeDefined();
    eventSelect?.valueChange.emit('checkInChanged');

    const filtered = http.expectOne(
      request =>
        request.url === '/api/log/audit' &&
        request.params.get('action') === 'checkInChanged' &&
        request.params.get('page') === '1',
    );
    filtered.flush({ items: [], total: 0 });
  });

  it('translates the visible target label and ID into an audit search', async () => {
    const { fixture, http, element } = render(true);
    http.expectOne(request => request.url === '/api/log/audit').flush({ items: [], total: 0 });
    await fixture.whenStable();
    const field = element.querySelector<HTMLInputElement>('input[type=search]');
    expect(field).not.toBeNull();
    if (!field) throw new Error('Search box missing');
    field.value = 'Lokale #23';
    field.dispatchEvent(new Event('input'));
    element.querySelector('form')?.dispatchEvent(new Event('submit', { cancelable: true }));

    const searched = http.expectOne(
      request =>
        request.url === '/api/log/audit' &&
        request.params.get('search') === 'Lokale #23' &&
        request.params.get('labeledTargetId') === '23' &&
        request.params.getAll('matchingTargets')?.includes('room') === true,
    );
    searched.flush({ items: [], total: 0 });
  });

  it('renders staff usernames, deleted-account fallbacks and empty actors, and combines filters', async () => {
    const { fixture, http, element } = render(false);
    const entry = { dateTime: '2026-12-18T21:00:00Z', level: 4, message: 'Rooms.GetRoom · HTTP 500 · 34 ms' };
    http
      .expectOne(request => request.url === '/api/log')
      .flush({
        items: [
          { ...entry, id: 1, actorUserId: 7, actorName: 'synthetic-staff' },
          { ...entry, id: 2, actorUserId: 9, actorName: null },
          { ...entry, id: 3, actorUserId: null, actorName: null },
        ],
        total: 3,
      });
    fixture.detectChanges();
    await fixture.whenStable();
    const rows = [...element.querySelectorAll('tbody tr')];
    expect(rows.map(row => row.children[2]?.textContent?.trim())).toEqual([
      'synthetic-staff',
      'log.unknownActor #9',
      '—',
    ]);

    const actor = element.querySelector<HTMLInputElement>('#log-actor');
    expect(actor?.getAttribute('aria-label')).toBe('log.diagnosticActor');
    expect(actor?.placeholder).toBe('log.actorSearchPlaceholder');
    if (!actor) throw new Error('Actor filter missing');
    actor.value = 'synthetic';
    actor.dispatchEvent(new Event('input'));
    const operation = fixture.debugElement
      .queryAll(By.directive(Select))
      .map(node => node.componentInstance as Select<string>)
      .find(select => select.inputId() === 'log-operation');
    expect(operation?.options()).toContainEqual({ value: 'Rooms.GetRoom', label: 'Hent lokale' });
    operation?.valueChange.emit('Rooms.GetRoom');
    http
      .expectOne(
        request =>
          request.url === '/api/log' &&
          request.params.get('actor') === 'synthetic' &&
          request.params.get('operation') === 'Rooms.GetRoom' &&
          request.params.get('logLevel') === '3' &&
          request.params.get('page') === '1',
      )
      .flush({ items: [], total: 0 });
  });

  it('shows the actor’s full name and record on the audit page', () => {
    const { fixture, http, element } = render(true);
    http
      .expectOne(request => request.url === '/api/log/audit')
      .flush({
        items: [
          {
            id: 1,
            occurredAtUtc: '2026-12-18T21:00:00Z',
            actorUserId: 7,
            actorName: 'synthetic-staff',
            actorFullName: 'Demonstration Participant',
            targetType: 'room',
            targetId: '23',
            action: 'create',
          },
          {
            id: 2,
            occurredAtUtc: '2026-12-18T21:00:00Z',
            actorUserId: 7,
            actorName: 'synthetic-staff',
            actorFullName: null,
            targetType: 'participant',
            targetId: '24',
            action: 'update',
            changedFields: ['birthDate'],
          },
        ],
        total: 2,
      });
    fixture.detectChanges();
    expect(element.querySelector('tbody')?.textContent).toContain('Demonstration Participant (synthetic-staff)');
    expect(element.querySelector('tbody')?.textContent).toContain('#23');
    expect(element.querySelector('thead')?.textContent).toContain('Ændring');
    expect(element.querySelectorAll('tbody tr')[0]?.textContent).toContain('—');
    expect(element.querySelectorAll('tbody tr')[1]?.textContent).toContain('Fødselsdato');
    expect(element.querySelector('#log-level')).toBeNull();
  });
});
