import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { TicketType } from '@shared/types';
import { AuthService } from '@shared/services';
import { TicketTypeDetailComponent } from './ticket-type-detail';

const type: TicketType = {
  id: 4,
  name: 'Indgang - Partout',
  price: 300,
  day: '2027-03-24',
  kind: 'Entrance',
  isAllConvention: true,
  ageGroup: 'Young',
  isForAleaMembers: true,
  isForOrganizers: false,
  isFastaFamily: false,
  isOfferedInSignup: true,
  soldCount: 7,
};

describe('TicketTypeDetailComponent', () => {
  const render = async (privileges: string[], found = true, shown: TicketType = type) => {
    await TestBed.configureTestingModule({
      imports: [TicketTypeDetailComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: '4' }) } } },
      ],
    }).compileComponents();
    TestBed.inject(AuthService).currentUser.set({
      id: 1,
      username: 'info',
      email: '',
      firstName: '',
      lastName: '',
      roles: [],
      privileges,
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(TicketTypeDetailComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    const request = http.expectOne('/api/ticket-types/4');
    if (found) request.flush(shown);
    else request.flush({}, { status: 404, statusText: 'Not found' });
    fixture.detectChanges();
    http.verify();
    return fixture.nativeElement as HTMLElement;
  };

  const text = (element: HTMLElement, selector: string) => element.querySelector(selector)?.textContent?.trim();

  it('shows the fields of the type', async () => {
    const element = await render(['entrance_view']);

    expect(text(element, '.id')).toBe('4');
    expect(text(element, '.name')).toBe('Indgang - Partout');
    expect(text(element, '.price')).toBe('DKK\u00a0300.00');
    // A partout type has no day of its own (2026-11-25)
    expect(element.querySelector('.day')).toBeNull();
    expect(text(element, '.kind')).toBe('tickets.kinds.Entrance');
    expect(text(element, '.all-convention')).toBe('common.yes');
    expect(element.querySelector('.digital')).toBeNull();
    expect(text(element, '.sold')).toBe('7');
    // "ret/slet" is for entrance_edit only
    expect(element.querySelector('a[href="/resources/tickets/4/edit"]')).toBeNull();
  });

  it('shows the day of a type for one day', async () => {
    const element = await render(['entrance_view'], true, { ...type, isAllConvention: false, day: '2027-03-25' });

    expect(text(element, '.day')).toBe('common.weekdays.Thursday 25/03');
  });

  it('shows no day for an Alea membership (2026-11-25)', async () => {
    const element = await render(['entrance_view'], true, { ...type, kind: 'AleaMembership', isAllConvention: false });

    expect(element.querySelector('.day')).toBeNull();
  });

  it('shows who the signup gives an entrance to, without FastaFamily (2026-12-06)', async () => {
    const element = await render(['entrance_view']);

    expect(text(element, '.age-group')).toBe('tickets.ageGroups.Young');
    expect(text(element, '.alea')).toBe('common.yes');
    expect(text(element, '.organizers')).toBe('common.no');
    expect(element.querySelector('.fasta-family')).toBeNull();
    expect(text(element, '.offered')).toBe('common.yes');
  });

  it('shows FastaFamily for a sleep ticket', async () => {
    const element = await render(['entrance_view'], true, { ...type, kind: 'Sleeping', isFastaFamily: true });

    expect(text(element, '.fasta-family')).toBe('common.yes');
    expect(text(element, '.age-group')).toBe('tickets.ageGroups.Young');
  });

  it('shows only "Kan vælges i tilmeldingen" for the other kinds', async () => {
    const element = await render(['entrance_view'], true, {
      ...type,
      kind: 'BankFee',
      ageGroup: 'All',
      isForAleaMembers: false,
      isOfferedInSignup: false,
    });

    expect(text(element, '.kind')).toBe('tickets.kinds.BankFee');
    expect(element.querySelector('.age-group')).toBeNull();
    expect(element.querySelector('.alea')).toBeNull();
    expect(element.querySelector('.organizers')).toBeNull();
    expect(element.querySelector('.fasta-family')).toBeNull();
    expect(text(element, '.offered')).toBe('common.no');
  });

  it('links "ret/slet" for entrance_edit', async () => {
    const element = await render(['entrance_edit']);

    expect(element.querySelector('a[href="/resources/tickets/4/edit"]')).not.toBeNull();
  });

  it('says so for an unknown type, like the previous system', async () => {
    const element = await render(['entrance_view'], false);

    expect(element.textContent).toContain('tickets.messages.notFound');
  });
});
