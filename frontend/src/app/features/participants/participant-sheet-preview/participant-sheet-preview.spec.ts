import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ParticipantSheetPreviewComponent } from './participant-sheet-preview';

describe('ParticipantSheetPreviewComponent', () => {
  let fixture: ComponentFixture<ParticipantSheetPreviewComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ParticipantSheetPreviewComponent);
    fixture.componentRef.setInput('participantId', 12);
    fixture.detectChanges();
    http.match(req => req.url.startsWith('/assets/i18n/')).forEach(req => req.flush({}));
  });

  afterEach(() => http.verify());

  it('only loads after opening and renders allocated activities and plain text', () => {
    http.expectNone('/api/participants/12/sheet');
    fixture.componentInstance.togglePreview();
    http.expectOne({ method: 'GET', url: '/api/participants/12/sheet' }).flush({
      displayName: 'Synthetic participant',
      isBasedOnStaffCheckIn: false,
      messageToParticipant: '<strong>Meet at the information desk</strong>',
      activities: [
        {
          title: 'Tildelt spil',
          titleEnglish: 'Assigned game',
          role: 'GameMaster',
          runNumber: 1,
          startsAt: '2027-03-25T10:00:00Z',
          endsAt: '2027-03-25T12:00:00Z',
          meetingRoom: 'Assembly room',
          runRoom: 'Play room',
        },
      ],
      heroShifts: [],
      tickets: [],
      lodging: [
        { date: '2027-03-24', room: 'Hal 1' },
        { date: '2027-03-28', room: 'Stillesalen' },
      ],
      meals: [],
      wear: [],
    });

    fixture.detectChanges();
    const card = fixture.nativeElement.querySelector('app-card') as HTMLElement;
    expect(card.textContent).toContain('Synthetic participant');
    expect(card.textContent).not.toContain('participantSheet.staffCheckedIn');
    expect(card.textContent).toMatch(/Assigned game|Tildelt spil/);
    expect(card.textContent).toContain('2027-03-25 11:00');
    expect(card.textContent).toContain('Assembly room');
    expect(card.textContent).toContain('Play room');
    expect(card.querySelector('time[datetime="2027-03-24"]')?.parentElement?.textContent).toContain('Hal 1');
    expect(card.querySelector('time[datetime="2027-03-28"]')?.parentElement?.textContent).toContain('Stillesalen');
    const note = card.querySelector('.participant-message');
    expect(note?.textContent).toContain('<strong>Meet at the information desk</strong>');
    expect(note?.querySelector('strong')).toBeNull();

    fixture.componentInstance.togglePreview();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-card')).toBeNull();
    expect(fixture.componentInstance.sheet()).toBeNull();
  });

  it('distinguishes a checked-in participant from a confirmed signup', () => {
    fixture.componentInstance.togglePreview();
    http.expectOne('/api/participants/12/sheet').flush({
      displayName: 'Checked-in participant',
      messageToParticipant: '',
      isBasedOnStaffCheckIn: true,
      activities: [],
      heroShifts: [],
      tickets: [],
      lodging: [],
      meals: [],
      wear: [],
    });

    fixture.detectChanges();
    const card = fixture.nativeElement.querySelector('app-card') as HTMLElement;
    expect(card.textContent).toContain('Checked-in participant');
    expect(card.textContent).toContain('participantSheet.staffCheckedIn');
    expect(card.textContent).not.toContain('participantSheet.assignedLodging');
  });

  it('cancels the request and closes the old preview when changing participants', () => {
    fixture.componentInstance.togglePreview();
    const oldRequest = http.expectOne('/api/participants/12/sheet');

    fixture.componentRef.setInput('participantId', 73);
    fixture.detectChanges();
    expect(oldRequest.cancelled).toBe(true);
    expect(fixture.componentInstance.isOpen()).toBe(false);
    expect(fixture.componentInstance.sheet()).toBeNull();
    http.expectNone('/api/participants/73/sheet');

    fixture.componentInstance.togglePreview();
    http.expectOne('/api/participants/73/sheet').flush({}, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role=status]')?.textContent).toContain('participantSheet.unavailable');
  });
});
