import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { Modal, Notifications } from '@shared/components';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { JuniorWaitlistComponent } from './junior-waitlist';
import { JuniorWaitlistOverview } from './junior-waitlist-api';

const url = '/api/management/junior-waitlist';
const open: JuniorWaitlistOverview = {
  occupied: 59,
  places: 60,
  waiting: 2,
  reservePlaces: 10,
  acceptedTicketId: 45,
  unavailableReason: null,
  entries: [
    {
      participantId: 701,
      name: 'First Example',
      submissionId: 801,
      updatedAt: '2027-01-01T10:00:00Z',
      reserveTicketId: 46,
      offerTotal: 250,
      paid: 0,
      unavailableReason: null,
    },
    {
      participantId: 702,
      name: 'Second Example',
      submissionId: 802,
      updatedAt: '2027-01-01T11:00:00Z',
      reserveTicketId: 46,
      offerTotal: 325,
      paid: 75,
      unavailableReason: null,
    },
  ],
};

describe('JuniorWaitlistComponent', () => {
  let http: HttpTestingController;
  const notifications = { success: vi.fn(), error: vi.fn() };
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [JuniorWaitlistComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: Notifications, useValue: notifications },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  function render(data = open) {
    const fixture = TestBed.createComponent(JuniorWaitlistComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    http.expectOne(url).flush(data);
    fixture.detectChanges();
    return fixture;
  }

  it('only submits the explicitly chosen participant and freezes the reviewed price', () => {
    const fixture = render();
    const buttons = (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('.entry button');
    buttons[1].click();
    fixture.detectChanges();
    http.expectNone(`${url}/702/offer`);
    const modal = fixture.debugElement.query(By.directive(Modal)).componentInstance as Modal;
    expect(modal.visible()).toBe(true);
    modal.confirmed.emit();
    const request = http.expectOne(`${url}/702/offer`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      expectedSubmissionId: 802,
      expectedUpdatedAt: '2027-01-01T11:00:00Z',
      expectedReserveTicketId: 46,
      expectedAcceptedTicketId: 45,
      expectedTotal: 325,
      expectedPaid: 75,
    });
    request.flush({ participantId: 702, submissionId: 900, total: 325, paid: 75 });
    http
      .expectOne(url)
      .flush({ ...open, occupied: 60, waiting: 1, unavailableReason: 'full', entries: [open.entries[0]] });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('.entry button')?.disabled).toBe(
      true,
    );
    expect(modal.visible()).toBe(false);
  });

  it('refreshes a stale offer without silently sending it again', () => {
    const fixture = render();
    (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('.entry button')?.click();
    fixture.detectChanges();
    const modal = fixture.debugElement.query(By.directive(Modal)).componentInstance as Modal;
    modal.confirmed.emit();
    http.expectOne(`${url}/701/offer`).flush({ reason: 'changed' }, { status: 409, statusText: 'Conflict' });
    http.expectOne(url).flush(open);
    fixture.detectChanges();
    http.expectNone(`${url}/701/offer`);
    expect(modal.visible()).toBe(false);
    expect(notifications.error).toHaveBeenCalled();
  });
});
