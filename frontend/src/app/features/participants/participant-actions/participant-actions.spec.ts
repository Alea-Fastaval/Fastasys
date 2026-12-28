import { AuthService } from '@shared/services';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { describe, it, expect, afterEach } from 'vitest';
import { Participant, ParticipantDetails, ParticipantPrice } from '@shared/types';
import { ParticipantActionsComponent, checkInDifference, participantActions } from './participant-actions';

// Only the fields the buttons look at matter here
const details = { checkedInAt: null, isAnnulled: false } as ParticipantDetails;
const price = { checkInTotal: 450 } as ParticipantPrice;
const editorView = { id: 7, canEdit: true, details, price, amountPaid: 450 } as Participant;
const viewerView = { id: 7, canEdit: false, details: null, price, amountPaid: 450 } as Participant;

describe('participantActions (the buttons at the top of the previous system participant page)', () => {
  it('shows editors every button in the previous system order', () => {
    expect(participantActions(editorView)).toEqual([
      'printCharacterSheet',
      'checkIn',
      'checkInAndPrint',
      'sendSignupEmail',
      'registerBankTransfer',
      'paymentMode',
    ]);
  });

  it('hides the check-in buttons once the participant is checked in, and for an annulled participant', () => {
    const checkedIn = { ...editorView, details: { ...details, checkedInAt: '2027-03-24T09:00:00Z' } };
    const annulled = { ...editorView, details: { ...details, isAnnulled: true } };

    expect(participantActions(checkedIn)).not.toContain('checkIn');
    expect(participantActions(checkedIn)).not.toContain('checkInAndPrint');
    expect(participantActions(annulled)).not.toContain('checkIn');
    expect(participantActions(annulled)).not.toContain('checkInAndPrint');
  });

  it('shows users who may only view participants the character sheet and the payment mode', () => {
    expect(participantActions(viewerView)).toEqual(['printCharacterSheet', 'paymentMode']);
  });
});

describe('checkInDifference (the previous system "Difference ved check-ind")', () => {
  const withTotal = (checkInTotal: number, amountPaid: number): Participant => ({
    ...editorView,
    price: { ...price, checkInTotal },
    amountPaid,
  });

  it('is the check-in total minus what was paid, in whole kroner rounded half away from zero like the API', () => {
    expect(checkInDifference(withTotal(600, 450))).toBe(150);
    expect(checkInDifference(withTotal(300, 450))).toBe(-150);
    expect(checkInDifference(withTotal(450, 450))).toBe(0);
    expect(checkInDifference(withTotal(450.5, 450))).toBe(1);
    expect(checkInDifference(withTotal(450.49, 450))).toBe(0);
  });
});

describe('ParticipantActionsComponent', () => {
  let http: HttpTestingController;

  afterEach(() => http.verify());

  const render = async (participant: Participant, mayResend = false) => {
    await TestBed.configureTestingModule({
      imports: [ParticipantActionsComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { hasPrivilege: () => mayResend } },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ParticipantActionsComponent);
    fixture.componentRef.setInput('participant', participant);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    fixture.detectChanges();
    let checkedIn = 0;
    fixture.componentInstance.checkedIn.subscribe(() => checkedIn++);
    return {
      fixture,
      component: fixture.componentInstance,
      element: fixture.nativeElement as HTMLElement,
      checkedIn: () => checkedIn,
    };
  };

  const button = (element: HTMLElement, action: string) =>
    element.querySelector<HTMLButtonElement>(`.action[data-action="${action}"] button`);

  it('shows the buttons that are not ported disabled, with a tooltip; Check in works', async () => {
    const { element } = await render(editorView);

    const actions = [...element.querySelectorAll<HTMLElement>('.action')];
    expect(actions.map(a => a.querySelector('button')?.textContent?.trim())).toEqual([
      'participants.actions.printCharacterSheet',
      'participants.actions.checkIn',
      'participants.actions.checkInAndPrint',
      'participants.actions.sendSignupEmail',
      'participants.actions.registerBankTransfer',
      'participants.actions.paymentMode',
    ]);
    const notPorted = actions.filter(a => a.dataset['action'] !== 'checkIn');
    expect(notPorted.every(a => a.querySelector('button')?.disabled)).toBe(true);
    expect(notPorted.every(a => a.title === 'participants.notPortedTitle')).toBe(true);
    expect(button(element, 'checkIn')?.disabled).toBe(false);
    expect(element.querySelector<HTMLElement>('.action[data-action="checkIn"]')?.title).toBe('');
  });

  it('queues an explicit signup confirmation resend only after confirmation', async () => {
    const { fixture, element } = await render(editorView, true);
    button(element, 'sendSignupEmail')?.click();
    http.expectOne('/api/management/signup-confirmations/7/status').flush({ state: 'ReviewRequired' });
    fixture.detectChanges();
    expect(element.textContent).toContain('participants.signupEmail.uncertain');
    http.expectNone('/api/management/signup-confirmations/7/resend');
    element.querySelector<HTMLButtonElement>('.prompt-buttons app-button button')?.click();
    const resend = http.expectOne('/api/management/signup-confirmations/7/resend');
    expect(resend.request.method).toBe('POST');
    expect(resend.request.body).toEqual({ acknowledgeUncertainDelivery: true });
    resend.flush(null, { status: 202, statusText: 'Accepted' });
    fixture.detectChanges();
    expect(element.textContent).toContain('participants.signupEmail.queued');
  });

  it('checks the participant in at once when nothing is owed', async () => {
    const { fixture, element, checkedIn } = await render(editorView);

    button(element, 'checkIn')?.click();
    const request = http.expectOne('/api/participants/7/check-in');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ addPaymentNote: false });
    request.flush({ participantId: 7, name: 'Testa', balance: 0, sleepsOnPremises: false, isUnder18: false });
    fixture.detectChanges();

    expect(element.querySelector('.check-in-message')?.textContent?.trim()).toBe('participants.checkIn.done');
    expect(element.querySelector('.check-in-message.error')).toBeNull();
    expect(checkedIn()).toBe(1);
  });

  it('asks first when the participant gets money back, and "Fortryd" doesn\'t check in', async () => {
    const { fixture, component, element, checkedIn } = await render({ ...editorView, amountPaid: 600 });

    button(element, 'checkIn')?.click();
    fixture.detectChanges();

    expect(component.outstanding()).toBe(-150);
    expect(element.querySelector('.check-in-prompt p')?.textContent).toBe('participants.checkIn.outstanding');
    expect(element.querySelector('.check-in-prompt h2')?.textContent?.trim()).toBe('participants.checkIn.refund');
    // The button can't be pressed again while the page asks
    expect(button(element, 'checkIn')?.disabled).toBe(true);

    element.querySelector<HTMLButtonElement>('.check-in-prompt app-button.cancel button')?.click();
    fixture.detectChanges();

    expect(element.querySelector('.check-in-prompt')).toBeNull();
    expect(button(element, 'checkIn')?.disabled).toBe(false);
    expect(checkedIn()).toBe(0);
  });

  it('asks the API to note the payment after "Marker betalt og fortsæt"', async () => {
    const { fixture, element, checkedIn } = await render({ ...editorView, price: { ...price, checkInTotal: 600 } });

    button(element, 'checkIn')?.click();
    fixture.detectChanges();
    expect(element.querySelector('.check-in-prompt h2')?.textContent?.trim()).toBe('participants.checkIn.pay');
    element.querySelector<HTMLButtonElement>('.check-in-prompt app-button.mark-paid button')?.click();
    const request = http.expectOne('/api/participants/7/check-in');
    expect(request.request.body).toEqual({ addPaymentNote: true });
    request.flush({ participantId: 7, name: 'Testa', balance: 150, sleepsOnPremises: false, isUnder18: false });
    fixture.detectChanges();

    expect(element.querySelector('.check-in-prompt')).toBeNull();
    expect(checkedIn()).toBe(1);
  });

  it.each([
    ['alreadyCheckedIn', 409, 'alreadyCheckedIn'],
    ['annulled', 409, 'annulled'],
    ['notFound', 404, 'notFound'],
    ['other', 500, 'unknown'],
  ])('says "Kunne ikke tjekke deltageren ind." with the reason (%s)', async (reason, status, key) => {
    const { fixture, element, checkedIn } = await render(editorView);

    button(element, 'checkIn')?.click();
    http
      .expectOne('/api/participants/7/check-in')
      .flush({ reason, participantId: 7 }, { status, statusText: 'Refused' });
    fixture.detectChanges();

    expect(element.querySelector('.check-in-message.error')?.textContent?.trim()).toBe(
      `participants.checkIn.failed checkIn.error checkIn.errors.${key}`,
    );
    expect(checkedIn()).toBe(0);
  });
});
