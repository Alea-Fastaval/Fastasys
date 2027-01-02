import { Modal, Select } from '@shared/components';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { describe, afterEach, it, expect, vi } from 'vitest';
import {
  Participant,
  ParticipantDetails,
  ParticipantOptions,
  ParticipantPrice,
  ParticipantProgramme,
} from '@shared/types';
import { AuthService } from '@shared/services';
import { ParticipantDetailComponent, editorValue } from './participant-detail';
import { ParticipantActivitySignupsComponent } from '@features/activities/public-api';
import { ParticipantPriceComponent } from '@features/payments/public-api';

const details: ParticipantDetails = {
  organizerAreaId: 2,
  organizerAreaName: 'Brætspilsdesigner',
  isAuthorOrDesigner: true,
  gameActivityId: null,
  gameActivityTitle: null,
  extraVouchers: 0,
  activityLanguages: ['Danish', 'English'],
  sleepingAreas: ['Organizer'],
  desiredHeroTasks: 2,
  desiredActivities: 3,
  superGameMaster: false,
  maxGameMasterRuns: null,
  juniorGameMaster: false,
  superRulesGuide: false,
  maxRulesGuideGames: null,
  superHero: false,
  setupHelpMonday: false,
  setupHelpTuesday: true,
  financialSupport: false,
  isAnnulled: true,
  isActivityLocked: false,
  signedUpAt: '2026-11-01T10:00:00Z',
  isLateSignup: false,
  checkedInAt: null,
  youthClub: '',
  photoConsent: false,
  adminNote: 'Intern note',
  messageToParticipant: '',
  paymentNote: '',
  commentNote: 'Glæder mig',
  heroForceNote: null,
  juniorContact: null,
  juniorComment: null,
  sleepingNote: null,
  wearOrders: [],
  tickets: [],
  meals: [],
  sleepingPlaces: null,
  idCard: { photoUrl: null, templateId: null, templateName: null, defaultTemplateName: null },
};

const programme: ParticipantProgramme = {
  activities: [
    {
      activityId: 4,
      title: 'Andet spil',
      start: '2027-03-24T09:00:00Z',
      end: '2027-03-24T13:00:00Z',
      role: 'Player',
      runId: 400,
      runNumber: 2,
      roomName: 'Lokale A1',
      roomLocation: 'Skolen',
    },
  ],
  activitySignups: [
    {
      activityId: 4,
      title: 'Andet spil',
      titleEnglish: 'Other game',
      scheduleId: 40,
      start: '2027-03-24T09:00:00Z',
      end: '2027-03-24T13:00:00Z',
      priority: 1,
      role: 'Player',
    },
  ],
  heroTasks: null,
  heroSignups: [],
};

const participant: Participant = {
  id: 7,
  firstName: 'Testa',
  lastName: 'Testesen',
  nickname: '',
  email: 'testa@example.invalid',
  phoneNumber: '11223344',
  addressLine1: 'Testvej 1',
  addressLine2: '',
  zipCode: '8000',
  city: 'Testby',
  countryCode: 'DK',
  countryName: 'Danmark',
  birthDate: '2001-02-03',
  isUnder18: false,
  pronouns: 'fsfo',
  preferredLanguage: 'Danish',
  categoryId: 1,
  categoryName: 'Deltager',
  amountPaid: 450,
  checkInBalance: null,
  previousId: 3,
  nextId: 9,
  canEdit: true,
  // The participant has nothing that costs anything and never confirmed a signup (original price 0)
  price: {
    originalPrice: 0,
    entry: 0,
    food: 0,
    wear: 0,
    signedUpActivities: 0,
    assignedActivities: 0,
    other: 0,
    alea: 0,
    signupTotal: 0,
    checkInTotal: 0,
  },
  programme,
  details,
};

const options: ParticipantOptions = {
  categories: [
    { id: 1, name: 'Deltager' },
    { id: 2, name: 'Arrangør' },
  ],
  organizerAreas: [
    { id: 1, nameDanish: 'Scenarieforfatter', nameEnglish: null },
    { id: 2, nameDanish: 'Brætspilsdesigner', nameEnglish: null },
  ],
  countries: [
    { code: 'DK', nameDanish: 'Danmark', nameEnglish: 'Denmark' },
    { code: 'AX', nameDanish: 'Åland', nameEnglish: 'Åland Islands' },
  ],
  games: [],
  idCardTemplates: [],
  ticketTypes: [],
};

describe('editorValue', () => {
  const editor = (value: string | number | boolean | null) => ({
    field: 'x',
    value,
    pronouns: { first: 'ns', second: 'no' },
  });

  it('sends what the API expects for each kind of field', () => {
    expect(editorValue('number', editor(''))).toBe(0);
    expect(editorValue('number', editor('12'))).toBe(12);
    expect(editorValue('optionalNumber', editor(''))).toBeNull();
    expect(editorValue('date', editor(''))).toBeNull();
    expect(editorValue('date', editor('1999-12-24'))).toBe('1999-12-24');
    expect(editorValue('pronouns', editor(null))).toBe('nsno');
    expect(editorValue('yesNo', editor(false))).toBe(false);
  });
});

describe('ParticipantDetailComponent (the previous system deltager/visdeltager)', () => {
  let httpMock: HttpTestingController;

  afterEach(() => {
    httpMock.verify();
  });

  // privileges, when given, are the user's only privileges; otherwise every privilege check answers mayEditActivities
  const setup = (loaded: Participant = participant, mayEditActivities = false, privileges?: string[]) => {
    const params = new BehaviorSubject(convertToParamMap({ id: String(loaded.id) }));
    TestBed.configureTestingModule({
      imports: [ParticipantDetailComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { paramMap: params } },
      ],
    });

    httpMock = TestBed.inject(HttpTestingController);
    // Only the seat editor link asks; it needs team_assignment_edit
    vi.spyOn(TestBed.inject(AuthService), 'hasPrivilege').mockImplementation((...keys: string[]) =>
      privileges ? keys.some(key => privileges.includes(key)) : mayEditActivities,
    );
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = TestBed.createComponent(ParticipantDetailComponent);
    fixture.detectChanges();
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    httpMock.expectOne(`/api/participants/${loaded.id}`).flush(loaded);
    if (loaded.canEdit) httpMock.expectOne('/api/participants/options').flush(options);
    fixture.detectChanges();

    return {
      fixture,
      component: fixture.componentInstance,
      element: fixture.nativeElement as HTMLElement,
      navigate,
      params,
    };
  };

  it('requires explicit admin capability and confirmation to revoke a reusable signup link', () => {
    const adminView = { ...participant, canRevokeSignupAccess: true };
    const { fixture, element } = setup(adminView);
    const button = element.querySelector<HTMLButtonElement>('.revoke-signup-access button');
    expect(button).not.toBeNull();
    if (!button) throw new Error('Missing revoke button');
    const confirmation = vi.spyOn(window, 'confirm').mockReturnValue(false);
    button.click();
    httpMock.expectNone('/api/admin/participants/7/signup-access/revoke');
    confirmation.mockReturnValue(true);
    button.click();
    const revoke = httpMock.expectOne('/api/admin/participants/7/signup-access/revoke');
    expect(revoke.request.method).toBe('POST');
    expect(revoke.request.body).toBeNull();
    revoke.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    expect(fixture.componentInstance.signupAccessRevoked()).toBe(true);
    confirmation.mockRestore();
  });

  it('does not show the revoke action to an ordinary participant editor', () => {
    const { element } = setup(participant);
    expect(element.querySelector('.revoke-signup-access')).toBeNull();
    httpMock.expectNone('/api/admin/participants/7/signup-access/revoke');
  });

  it('offers the selected Junior reserve from the participant detail with an explicit reviewed confirmation', () => {
    const reserve = { ...participant, canEdit: false, details: null, canOfferJuniorPlace: true };
    const { fixture, element } = setup(reserve, false, ['participant_view', 'junior_waitlist_manage']);
    const button = element.querySelector<HTMLButtonElement>('app-junior-place-offer button');
    expect(button).not.toBeNull();
    button?.click();
    const url = `/api/participants/${reserve.id}/junior-offer`;
    const review = httpMock.expectOne(url);
    expect(review.request.method).toBe('GET');
    review.flush({
      participantId: reserve.id,
      submissionId: 801,
      updatedAt: '2027-01-01T10:00:00Z',
      reserveTicketId: 46,
      reserveTicketName: 'Indgang Junior Reserve',
      acceptedTicketId: 45,
      acceptedTicketName: 'Indgang Junior',
      offerTotal: 325,
      paid: 75,
      occupied: 59,
      places: 60,
      unavailableReason: null,
    });
    fixture.detectChanges();
    httpMock.expectNone(r => r.url === url && r.method === 'POST');
    const modal = fixture.debugElement.query(By.directive(Modal)).componentInstance as Modal;
    expect(modal.visible()).toBe(true);
    modal.confirmed.emit();
    const offer = httpMock.expectOne(url);
    expect(offer.request.method).toBe('POST');
    expect(offer.request.body).toEqual({
      expectedSubmissionId: 801,
      expectedUpdatedAt: '2027-01-01T10:00:00Z',
      expectedReserveTicketId: 46,
      expectedAcceptedTicketId: 45,
      expectedTotal: 325,
      expectedPaid: 75,
    });
    offer.flush({ participantId: reserve.id, submissionId: 900, total: 325, paid: 75 });
    httpMock.expectOne(`/api/participants/${reserve.id}`).flush({ ...reserve, canOfferJuniorPlace: false });
    fixture.detectChanges();
    expect(element.querySelector('app-junior-place-offer')).toBeNull();
  });

  it.each([null, 'paymentPending', 'reserveFull', 'offerChanged', 'offerMailUncertain'])(
    'reviews manual Junior withdrawal and only posts when eligible (%s)',
    unavailableReason => {
      const offered = { ...participant, canEdit: false, details: null, canWithdrawJuniorPlace: true };
      const { fixture, element } = setup(offered, false, ['participant_view', 'junior_waitlist_manage']);
      element.querySelector<HTMLButtonElement>('app-junior-place-offer button')?.click();
      const url = `/api/participants/${offered.id}/junior-offer/withdrawal`;
      const review = httpMock.expectOne(url);
      expect(review.request.method).toBe('GET');
      review.flush({
        participantId: offered.id,
        submissionId: 900,
        updatedAt: '2027-01-01T10:00:00Z',
        reserveTicketId: 46,
        reserveTicketName: 'Indgang Junior Reserve',
        acceptedTicketId: 45,
        acceptedTicketName: 'Indgang Junior',
        offerTotal: 85,
        paid: 0,
        occupied: 9,
        places: 10,
        unavailableReason,
      });
      fixture.detectChanges();
      httpMock.expectNone(r => r.url === url && r.method === 'POST');
      const modal = fixture.debugElement.query(By.directive(Modal)).componentInstance as Modal;
      expect(modal.okDisabled()).toBe(unavailableReason !== null);
      modal.confirmed.emit();
      if (unavailableReason !== null) {
        httpMock.expectNone(r => r.url === url && r.method === 'POST');
        return;
      }
      const result = httpMock.expectOne(url);
      expect(result.request.method).toBe('POST');
      expect(result.request.body).toEqual({
        expectedSubmissionId: 900,
        expectedUpdatedAt: '2027-01-01T10:00:00Z',
        expectedReserveTicketId: 46,
        expectedAcceptedTicketId: 45,
        expectedTotal: 85,
        expectedPaid: 0,
      });
      result.flush({ participantId: offered.id, submissionId: 901, total: 85, paid: 0 });
      httpMock.expectOne(`/api/participants/${offered.id}`).flush({ ...offered, canWithdrawJuniorPlace: false });
      fixture.detectChanges();
      expect(element.querySelector('app-junior-place-offer')).toBeNull();
    },
  );

  it('does not expose the Junior action to an ordinary edit-only profile', () => {
    const { element } = setup({ ...participant, canOfferJuniorPlace: false }, false, ['participant_edit']);
    expect(element.querySelector('app-junior-place-offer')).toBeNull();
  });

  it('blocks full-capacity offers and does not submit without explicit review', () => {
    const reserve = { ...participant, canEdit: false, details: null, canOfferJuniorPlace: true };
    const { fixture, element } = setup(reserve, false, ['participant_view', 'junior_waitlist_manage']);
    element.querySelector<HTMLButtonElement>('app-junior-place-offer button')?.click();
    const url = `/api/participants/${reserve.id}/junior-offer`;
    httpMock.expectOne(url).flush({
      participantId: reserve.id,
      submissionId: 801,
      updatedAt: '2027-01-01T10:00:00Z',
      reserveTicketId: 46,
      reserveTicketName: 'Indgang Junior Reserve',
      acceptedTicketId: 45,
      acceptedTicketName: 'Indgang Junior',
      offerTotal: 325,
      paid: 75,
      occupied: 60,
      places: 60,
      unavailableReason: 'full',
    });
    fixture.detectChanges();
    const modal = fixture.debugElement.query(By.directive(Modal)).componentInstance as Modal;
    expect(modal.okDisabled()).toBe(true);
    modal.confirmed.emit();
    httpMock.expectNone(r => r.url === url && r.method === 'POST');
  });

  const field = (component: ParticipantDetailComponent, name: string) => {
    const all = [
      ...component.personalFields,
      ...component.organizerFields,
      ...component.preferenceFields,
      ...component.statusFields,
      ...component.otherFields,
      ...component.noteFields,
    ];
    const def = all.find(f => f.field === name);
    if (!def) throw new Error(`No field ${name}`);
    return def;
  };

  const shown = (component: ParticipantDetailComponent) => {
    const p = component.participant();
    if (!p) throw new Error('No participant is shown');
    return p;
  };

  const openEditor = (component: ParticipantDetailComponent) => {
    const editor = component.editor();
    if (!editor) throw new Error('No field is being edited');
    return editor;
  };

  const choices = (component: ParticipantDetailComponent, name: string) => {
    const options = field(component, name).options;
    if (!options) throw new Error(`${name} has no options`);
    return options();
  };

  it('renders the annulled editor overview, notes, navigation and disabled actions', () => {
    const { fixture, element } = setup();

    expect(element.textContent).toContain('Testa');
    expect(element.textContent).toContain('03-02-2001');
    expect(element.textContent).toContain('Brætspilsdesigner');
    // The previous system shows the raw set values
    expect(element.textContent).toContain('dansk, engelsk');
    expect(element.textContent).toContain('organizer');
    // Annulleret: Ja in red
    expect(element.querySelector('.annulled')).not.toBeNull();
    // The admin note and the one signup note given; the missing signup notes are not shown
    expect(element.textContent).toContain('Glæder mig');
    const sidebar = [...element.querySelectorAll('.info-boxes > *')].map(box => box.tagName.toLowerCase());
    expect(sidebar).toEqual(['app-participant-id-card', 'app-participant-price']);
    // Tickets, food and wear are ported (the participant has none)
    expect(element.querySelector('.detail-main app-participant-entrance-food .line.entrance')).not.toBeNull();
    expect(element.querySelector('.detail-main app-participant-entrance-food .line.meals')).not.toBeNull();
    expect(element.querySelector('.detail-main app-participant-wear .wear-orders')).not.toBeNull();
    // The IDkort box works: photo upload, the card, and the template
    expect(
      element.querySelector('.info-boxes app-participant-id-card app-button.photo-upload a')?.getAttribute('href'),
    ).toBe('/participants/7/photo');
    expect(element.querySelector('.detail-main app-participant-sleeping .not-ported')).not.toBeNull();
    // The Pris breakdown is ported too
    expect(element.querySelector('.info-boxes app-participant-price .price-breakdown')).not.toBeNull();
    // The Stamkort groups activities above the notes, in the main column.
    expect(element.querySelector('.detail-main .activity-boxes + .notes')).not.toBeNull();
    expect(element.querySelector('app-participant-activities .activity-table tbody')?.textContent).toContain(
      'Andet spil',
    );
    // Heltestyrke, Opgaver says that the hero force is not ported; Heltestyrken, Tilmeldinger is real
    expect(element.querySelector('.activity-boxes app-participant-hero-tasks .not-ported')).not.toBeNull();
    expect(element.querySelector('.activity-boxes app-participant-hero-signups .hero-table')).not.toBeNull();

    // The fixture's participant is annulled, so there is no check-in

    const actions = [...element.querySelectorAll<HTMLElement>('app-participant-actions .action')];
    expect(actions.map(a => a.dataset['action'])).toEqual([
      'printCharacterSheet',
      'sendSignupEmail',
      'registerBankTransfer',
      'paymentMode',
    ]);
    expect(actions.every(a => a.querySelector('button')?.disabled)).toBe(true);
    // The Spillerseddel link of Personlig info too
    expect(element.querySelector<HTMLButtonElement>('.card-actions app-button.character-sheet button')?.disabled).toBe(
      true,
    );

    const links = [...element.querySelectorAll('.page-footer a')].map(a => a.getAttribute('href'));
    expect(links).toEqual(['/participants/3', '/participants/9']);

    const boxes = [...element.querySelectorAll<HTMLElement>('.notes .note-box')];
    // Admin note, message to the participant, finance note and the one signup note given
    expect(boxes.length).toBe(4);
    expect(boxes[0].textContent?.trim()).toBe('Intern note');
    expect(boxes[0].querySelector('.placeholder')).toBeNull();
    expect(boxes[1].querySelector('.placeholder')?.textContent).toContain('participants.notePlaceholder');
    expect(boxes[1].getAttribute('role')).toBe('button');

    expect(element.querySelector('.checkin-balance dd')?.textContent?.trim()).toBe('participants.notCheckedIn');
    expect(fixture.debugElement.query(By.directive(ParticipantPriceComponent)).componentInstance.amountPaid()).toBe(
      450,
    );

    expect(element.querySelector('.in-hero-force dd')?.textContent?.trim()).toBe('common.no');
    expect(element.querySelector('.signed-up')?.classList.contains('late-signup')).toBe(false);
    expect(element.querySelector('.under-18-banner')).toBeNull();
    expect(element.querySelector('.under-18-tag')).toBeNull();
    expect(element.querySelector('app-button.edit-seats a')).toBeNull();
  });

  it.each([
    [['entrance_participant_edit'], true],
    [['food_participant_edit'], true],
    [['wear_participant_edit'], false],
  ])('shows the Indgang/Mad box "Ret/slet" to a user with %j: %s', (privileges, isShown) => {
    // The edit page has an Indgang part (tickets) and a Mad part (food); either is reason enough to open it
    const { element } = setup(participant, false, privileges);

    const edit = element.querySelector('app-participant-entrance-food app-button.edit-entrance-food a');
    expect(edit?.getAttribute('href') ?? null).toBe(isShown ? '/participants/7/entrance-food-wear' : null);
  });

  it('summarizes the participant and places the ID card and prices next to the record', () => {
    const { element } = setup({
      ...participant,
      details: { ...details, isAnnulled: false, checkedInAt: '2027-03-24T09:00:00Z' },
    });

    const identity = element.querySelector('.identity-card');
    expect(identity?.querySelector('h1')?.textContent?.trim()).toBe('Testa Testesen');
    expect(identity?.querySelector('.identity-id')?.textContent?.trim()).toBe('#7');
    expect(identity?.querySelector('.identity-badges')?.textContent).toContain('Deltager');
    expect(identity?.querySelector('.identity-badges')?.textContent).toContain('participants.fields.checkedInAt');
    expect(element.querySelector('.detail-main')?.textContent).toContain('testa@example.invalid');
    expect(element.querySelector('.info-boxes app-participant-id-card')).not.toBeNull();
    expect(element.querySelector('.info-boxes app-participant-price')).not.toBeNull();
  });

  // The previous system participant.js checkIn: the participant owes 150, so the page asks first, then checks in and reloads
  it('checks the participant in after "Marker betalt og fortsæt" and shows the balance', () => {
    const owing: Participant = {
      ...participant,
      price: { ...participant.price, assignedActivities: 600, checkInTotal: 600 },
      details: { ...details, isAnnulled: false },
    };
    const { fixture, element } = setup(owing);

    expect(element.querySelector('.action[data-action="checkInAndPrint"]')).not.toBeNull();
    element.querySelector<HTMLButtonElement>('.action[data-action="checkIn"] button')?.click();
    fixture.detectChanges();
    expect(element.querySelector('.check-in-prompt h2')?.textContent?.trim()).toBe('participants.checkIn.pay');

    element.querySelector<HTMLButtonElement>('.check-in-prompt app-button.mark-paid button')?.click();
    const request = httpMock.expectOne('/api/participants/7/check-in');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ addPaymentNote: true });
    request.flush({ participantId: 7, name: 'Testa', balance: 150, sleepsOnPremises: false, isUnder18: false });
    httpMock.expectOne('/api/participants/7').flush({
      ...owing,
      amountPaid: 600,
      checkInBalance: 150,
      details: { ...owing.details, checkedInAt: '2027-03-24T09:00:00Z' },
    });
    fixture.detectChanges();

    expect(element.querySelector('.check-in-message')?.textContent?.trim()).toBe('participants.checkIn.done');
    expect(element.querySelector('.check-in-prompt')).toBeNull();
    expect(element.querySelector('.action[data-action="checkIn"]')).toBeNull();
    expect(element.querySelector('.checkin-balance dd')?.textContent?.trim()).toBe('DKK\u00a0150.00');
    // "Forudbetalt" stays what was paid before check-in
    expect(fixture.debugElement.query(By.directive(ParticipantPriceComponent)).componentInstance.amountPaid()).toBe(
      450,
    );
  });

  it('shows "Med i Heltestyrken" from the hero force signups', () => {
    const signup = { category: 'Forplejning', date: '2027-03-24', hours: '7-12' };
    const withSignups = setup({ ...participant, programme: { ...programme, heroSignups: [signup] } });
    expect(withSignups.element.querySelector('.in-hero-force dd')?.textContent?.trim()).toBe('common.yes');
  });

  it('shows Tilmeldt in white on red for a late signup, like the previous system', () => {
    const late = setup({ ...participant, details: { ...details, isLateSignup: true } });
    const signedUp = late.element.querySelector('.signed-up');
    expect(signedUp?.textContent?.trim()).toBe('2026-11-01');
    expect(signedUp?.classList.contains('late-signup')).toBe(true);
  });

  it('shows the nickname and an internal notes indicator in the identity header without exposing note text there', () => {
    const { element } = setup({ ...participant, nickname: 'Terningen' });
    const header = element.querySelector('.identity-heading');
    expect(header?.querySelector('.identity-nickname')?.textContent).toContain('Terningen');
    expect(header?.querySelector('.has-admin-note')?.textContent?.trim()).toBe('participants.detail.hasAdminNote');
    expect(header?.textContent).not.toContain('Intern note');
  });

  it('omits empty header indicators and keeps sleeping preferences with the sleeping information', () => {
    const { element } = setup({ ...participant, details: { ...details, adminNote: '  ' } });
    expect(element.querySelector('.identity-nickname')).toBeNull();
    expect(element.querySelector('.has-admin-note')).toBeNull();
    expect(element.querySelector('.under-18-banner')).toBeNull();
    expect(element.textContent).not.toContain('participants.fields.sleepingAreas');
    expect(element.querySelector('app-participant-sleeping')?.textContent).toContain(
      'participants.sleeping.preferredAreas: Organizer',
    );
  });

  it('marks a participant who is under 18 with a banner and a tag next to Fødselsdato', () => {
    const { element } = setup({ ...participant, birthDate: '2011-02-03', isUnder18: true });

    // Above the participant record, where staff can see it before the detailed fields
    const banner = element.querySelector('.under-18-banner');
    expect(banner?.textContent?.trim()).toBe('participants.under18');
    expect(banner?.closest('.identity-badges')).not.toBeNull();
    const birthDate = [...element.querySelectorAll('.field')].find(f =>
      f.querySelector('dt')?.textContent?.includes('participants.fields.birthDate'),
    );
    expect(birthDate?.querySelector('dd')?.textContent).toContain('03-02-2011');
    expect(birthDate?.querySelector('.under-18-tag')?.textContent?.trim()).toBe('participants.under18Tag');
  });

  it('shows the under-18 marking even to a read-only viewer', () => {
    const viewer = setup({ ...participant, canEdit: false, programme: null, details: null, isUnder18: true });
    // The marking is about the personal info, which viewers see too
    expect(viewer.element.querySelector('.under-18-banner')).not.toBeNull();
    expect(viewer.element.querySelector('.under-18-tag')).not.toBeNull();
    expect(viewer.element.querySelector('.has-admin-note')).toBeNull();
  });

  it('passes the price and the amount paid to the Pris breakdown box', () => {
    const price: ParticipantPrice = {
      originalPrice: 0,
      entry: 400,
      food: 150,
      wear: 200,
      signedUpActivities: 90,
      assignedActivities: 30,
      other: 75,
      alea: 50,
      signupTotal: 965,
      checkInTotal: 905,
    };
    const { element } = setup({ ...participant, price });

    // Prepaid 450 (amountPaid), so 965 - 450 is still to pay for the signup
    expect(element.querySelector('app-participant-price .signup-difference .amount')?.textContent?.trim()).toBe(
      'DKK\u00a0515.00',
    );
  });

  it('turns a clicked note into a focused text box and saves it', () => {
    const { component, fixture, element } = setup();

    element.querySelectorAll<HTMLElement>('.notes .note-box')[1].click();
    fixture.detectChanges();
    const textarea = element.querySelector<HTMLTextAreaElement>('.notes app-input.note-box textarea');
    expect(textarea).not.toBeNull();
    expect(document.activeElement).toBe(textarea);

    openEditor(component).value = 'Husk at hente nøglen';
    component.submitEdit(field(component, 'messageToParticipant'));
    const req = httpMock.expectOne('/api/participants/7/fields/messageToParticipant');
    expect(req.request.body).toEqual({ value: 'Husk at hente nøglen' });
    req.flush({ ...participant, details: { ...details, messageToParticipant: 'Husk at hente nøglen' } });
    fixture.detectChanges();

    expect(element.querySelector('.notes textarea')).toBeNull();
    expect(element.querySelector('.note.saved')?.textContent).toContain('Husk at hente nøglen');
  });

  it('shows the Aktivitetstilmeldinger box after Aktiviteter and reloads the participant when a wish changes', () => {
    const { fixture, element } = setup();

    // The previous system's two rows: Aktiviteter | Heltestyrke, Opgaver and Aktivitetstilmeldinger | Heltestyrken, Tilmeldinger
    const boxes = [...element.querySelectorAll('.activity-boxes > *')].map(box => box.tagName.toLowerCase());
    expect(boxes).toEqual([
      'app-participant-activities',
      'app-participant-hero-tasks',
      'app-participant-activity-signups',
      'app-participant-hero-signups',
    ]);
    expect(element.querySelector('app-participant-activity-signups tbody')?.textContent).toContain(
      'Andet spil / Other game',
    );
    expect(element.querySelector('app-participant-activity-signups app-button.edit-signups a')).not.toBeNull();

    const box = fixture.debugElement.query(By.directive(ParticipantActivitySignupsComponent))
      .componentInstance as ParticipantActivitySignupsComponent;
    box.changed.emit();
    httpMock
      .expectOne('/api/participants/7')
      .flush({ ...participant, programme: { ...programme, activitySignups: [] } });
    fixture.detectChanges();

    expect(element.querySelector('app-participant-activity-signups tbody tr.signup')).toBeNull();
  });

  it('links the Aktiviteter box to the seat editor for users who may edit activities', () => {
    const { element } = setup(participant, true);

    expect(element.querySelector('app-participant-activities app-button.edit-seats a')?.getAttribute('href')).toBe(
      '/participants/7/activities',
    );
  });

  it('does not allow seat edits or wish edits for activity-locked participants', () => {
    const locked = setup({ ...participant, details: { ...details, isActivityLocked: true } }, true);
    expect(locked.element.querySelector('app-button.edit-seats a')).toBeNull();
    expect(locked.element.querySelector('app-participant-activity-signups app-button.edit-signups a')).toBeNull();
  });

  it('shows only the personal info to users who may only view participants', () => {
    const { component, element } = setup({ ...participant, canEdit: false, programme: null, details: null });

    expect(component.options()).toBeNull();
    expect(element.textContent).toContain('Testa');
    expect(element.querySelector('.notes')).toBeNull();
    expect(element.querySelector('.editable')).toBeNull();
    // The previous system hides the Indgang/Mad, IDkort, Soveplads and Wear boxes from its Read-only roles too, but shows them the
    // Pris breakdown
    const boxes = [...element.querySelectorAll('.info-boxes > *')].map(box => box.tagName.toLowerCase());
    expect(boxes).toEqual(['app-participant-price']);
    // and the boxes below the notes from its Read-only role
    expect(element.querySelector('.activity-boxes')).toBeNull();
    // Clicking does nothing
    component.startEdit(field(component, 'firstName'), shown(component));
    expect(component.editor()).toBeNull();
    // Of the buttons, the previous system's Read-only role can use the character sheet and the payment mode
    const actions = [...element.querySelectorAll<HTMLElement>('app-participant-actions .action')].map(
      a => a.dataset['action'],
    );
    expect(actions).toEqual(['printCharacterSheet', 'paymentMode']);
    expect(element.querySelector('.card-actions app-button.character-sheet button')).not.toBeNull();
    expect(element.querySelector('.card-actions a')).toBeNull();
    // Nor can they make a new password
    expect(element.querySelector('.card-actions app-button.new-password')).toBeNull();

    expect(element.querySelector('.identity-badges')?.textContent?.trim()).toBe('Deltager');
    expect(element.querySelector('.identity-meta')?.textContent).not.toContain('Brætspilsdesigner');
    expect(element.querySelector('.identity-actions [data-action="checkIn"]')).toBeNull();
    expect(element.querySelector('.info-boxes app-participant-id-card')).toBeNull();
  });

  it('makes a new password after the user confirms, and shows it once', () => {
    // Agreed 2026-12-07: the API keeps only the password's hash, so the user passes the new one on
    const { component, element, fixture, params } = setup();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true);
    const button = () => element.querySelector<HTMLButtonElement>('.card-actions app-button.new-password button');

    button()?.click();
    httpMock.expectNone({ method: 'POST' });
    button()?.click();
    fixture.detectChanges();
    expect(button()?.disabled).toBe(true);
    httpMock.expectOne({ method: 'POST', url: '/api/participants/7/password' }).flush({ password: '482913' });
    fixture.detectChanges();

    expect(confirm).toHaveBeenCalledWith('participants.newPassword.confirm');
    expect(component.newPassword()).toBe('482913');
    expect(element.querySelector('.new-password-shown')).not.toBeNull();
    expect(button()?.disabled).toBe(false);

    // Gone when the next participant is shown
    params.next(convertToParamMap({ id: '9' }));
    httpMock.expectOne('/api/participants/9').flush({ ...participant, id: 9 });
    fixture.detectChanges();
    expect(component.newPassword()).toBeNull();
    expect(element.querySelector('.new-password-shown')).toBeNull();
  });

  it('says so when no new password could be made', () => {
    const { component, element, fixture } = setup();
    vi.spyOn(window, 'confirm').mockReturnValue(true);

    component.createPassword(shown(component));
    httpMock
      .expectOne({ method: 'POST', url: '/api/participants/7/password' })
      .flush(null, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(component.errorKey()).toBe('passwordCreateFailed');
    expect(component.newPassword()).toBeNull();
    expect(element.querySelector('.new-password-shown')).toBeNull();
    expect(component.passwordBusy()).toBe(false);
  });

  it('shows the activity boxes, read-only, to viewers who may view activities', () => {
    // The previous system's "Read-only activity" role (agreed 2026-11-18): the API sends the programme but not the details
    const { element } = setup({ ...participant, canEdit: false, details: null }, true);

    expect(element.querySelector('.notes')).toBeNull();
    const boxes = [...element.querySelectorAll('.activity-boxes > *')].map(box => box.tagName.toLowerCase());
    expect(boxes).toEqual([
      'app-participant-activities',
      'app-participant-hero-tasks',
      'app-participant-activity-signups',
      'app-participant-hero-signups',
    ]);
    expect(element.querySelector('app-participant-activities .activity-table tbody')?.textContent).toContain(
      'Andet spil',
    );
    // Without the details nothing can be changed, even with the right to edit activities
    expect(element.querySelector('app-button.edit-seats a')).toBeNull();
    expect(element.querySelector('app-button.edit-signups a')).toBeNull();
  });

  it('saves a clicked field and clears the success indicator after two seconds', () => {
    const { component, fixture, element } = setup();
    const def = field(component, 'lastName');

    component.startEdit(def, shown(component));
    expect(component.editor()?.value).toBe('Testesen');
    openEditor(component).value = 'van der Berg';
    component.submitEdit(def);

    const req = httpMock.expectOne('/api/participants/7/fields/lastName');
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ value: 'van der Berg' });

    // Control the blink timer instead of relying on the test runner's elapsed wall time.
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    try {
      req.flush({ ...participant, lastName: 'van der Berg' });
      fixture.detectChanges();

      expect(component.participant()?.lastName).toBe('van der Berg');
      expect(component.editor()).toBeNull();
      expect(component.saved()).toBe('lastName');
      expect(element.querySelector('.field.saved')?.textContent).toContain('van der Berg');

      vi.advanceTimersByTime(1999);
      fixture.detectChanges();
      expect(element.querySelector('.field.saved')).not.toBeNull();

      vi.advanceTimersByTime(1);
      fixture.detectChanges();
      expect(component.saved()).toBeNull();
      expect(element.querySelector('.field.saved')).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('saves the pronoun widget as one value', () => {
    const { component } = setup();
    const def = field(component, 'pronouns');

    component.startEdit(def, shown(component));
    expect(component.editor()?.pronouns).toEqual({ first: 'fs', second: 'fo' });
    component.changeFirstPronoun('ask');
    component.submitEdit(def);

    httpMock.expectOne('/api/participants/7/fields/pronouns').flush({ ...participant, pronouns: 'ask' });
    expect(component.participant()?.pronouns).toBe('ask');
  });

  it('shows pronouns not given yet blank and saves only once some are picked', () => {
    // The previous system showed "Ingen" and could save it; since 2026-11-21 nobody can be given no pronouns
    const { component, fixture, element } = setup({ ...participant, pronouns: 'none' });
    const def = field(component, 'pronouns');
    const editing = () => {
      const editor = component.editor();
      if (!editor) throw new Error('No field is being edited');
      return editor;
    };
    expect(def.text?.(shown(component))).toBe('');

    component.startEdit(def, shown(component));
    fixture.detectChanges();
    const first = fixture.debugElement.query(By.css('app-select[name="first"]')).componentInstance as Select<string>;
    expect(first.zorroOptions().map(option => option.value)).toEqual(['', 'ns', 'no', 'fs', 'fo', 'ms', 'mo', 'ask']);
    expect(element.querySelector('app-select[name="second"]')).toBeNull();
    expect(component.canSubmit(def, editing())).toBe(false);
    component.submitEdit(def);
    httpMock.expectNone('/api/participants/7/fields/pronouns');

    component.changeFirstPronoun('ms');
    expect(component.canSubmit(def, editing())).toBe(true);
    component.submitEdit(def);
    httpMock.expectOne('/api/participants/7/fields/pronouns').flush({ ...participant, pronouns: 'msmo' });
    expect(component.participant()?.pronouns).toBe('msmo');
  });

  it('keeps the editor open with an error when the save fails', () => {
    const { component } = setup();
    const def = field(component, 'birthDate');

    component.startEdit(def, shown(component));
    component.submitEdit(def);
    httpMock
      .expectOne('/api/participants/7/fields/birthDate')
      .flush({ message: 'bad' }, { status: 400, statusText: 'Bad Request' });

    expect(component.errorKey()).toBe('fieldUpdateFailed');
    expect(component.failed()).toBe('birthDate');
    expect(component.editor()).not.toBeNull();
  });

  it('offers no organizer area first and sorts the countries in Danish order', () => {
    const { component } = setup();

    const areas = choices(component, 'organizerAreaId');
    expect(areas[0]).toMatchObject({ value: null, labelKey: 'participants.noOrganizerArea' });
    const countries = choices(component, 'countryCode').map(o => o.label);
    expect(countries).toEqual(['Danmark', 'Åland']);
  });

  it('goes to the previous and next participant with the arrow keys', () => {
    const { component, navigate } = setup();

    component.onKeyUp(new KeyboardEvent('keyup', { key: 'ArrowLeft' }));
    component.onKeyUp(new KeyboardEvent('keyup', { key: 'ArrowRight' }));

    expect(navigate).toHaveBeenCalledWith(['/participants', 3]);
    expect(navigate).toHaveBeenCalledWith(['/participants', 9]);
  });

  it('loads the next participant when the id in the URL changes', () => {
    const { component, params } = setup();

    params.next(convertToParamMap({ id: '9' }));
    httpMock.expectOne('/api/participants/9').flush({ ...participant, id: 9, firstName: 'Næste' });

    expect(component.participant()?.firstName).toBe('Næste');
  });

  it('shows that the participant was not found', () => {
    const params = new BehaviorSubject(convertToParamMap({ id: '404' }));
    TestBed.configureTestingModule({
      imports: [ParticipantDetailComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { paramMap: params } },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ParticipantDetailComponent);
    fixture.detectChanges();
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    httpMock
      .expectOne('/api/participants/404')
      .flush({ message: 'Participant not found' }, { status: 404, statusText: 'Not Found' });

    expect(fixture.componentInstance.notFound()).toBe(true);
  });
});
