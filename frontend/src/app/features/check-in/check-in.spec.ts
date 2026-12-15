import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { afterEach, describe, expect, it } from 'vitest';
import { CheckInResult } from '@shared/types';
import { CheckInComponent } from './check-in';

const result: CheckInResult = {
  participantId: 4,
  name: 'Kaptajnen',
  balance: 0,
  sleepsOnPremises: false,
  isUnder18: false,
};

describe('CheckInComponent (the previous system participant/checkin)', () => {
  let http: HttpTestingController;

  afterEach(() => http.verify());

  const render = async () => {
    await TestBed.configureTestingModule({
      imports: [CheckInComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(CheckInComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    return { fixture, component: fixture.componentInstance, element: fixture.nativeElement as HTMLElement };
  };

  const notes = (element: HTMLElement) =>
    [...element.querySelectorAll<HTMLElement>('.note')].map(note => [
      note.className.replace('note', '').trim(),
      note.textContent,
    ]);

  // What the user does: type the id in the field and press the button, or Enter
  it.each(['button', 'enter'])('sends the id typed in the field (%s)', async how => {
    const { fixture, element } = await render();

    const input = element.querySelector<HTMLInputElement>('input#user-id');
    if (!input) throw new Error('No id field');
    input.value = '4';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
    if (how === 'button') {
      element.querySelector<HTMLButtonElement>('app-button.check-in button')?.click();
    } else {
      input.dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter', bubbles: true }));
    }

    const request = http.expectOne('/api/check-in');
    expect(request.request.body).toEqual({ input: '4' });
    request.flush(result);
  });

  it('checks the scanned participant in and offers "Undo"', async () => {
    const { fixture, component, element } = await render();

    component.userId = '4';
    component.checkIn();
    expect(component.userId).toBe('');
    const request = http.expectOne('/api/check-in');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ input: '4' });
    request.flush(result);
    fixture.detectChanges();

    expect(element.querySelector('.registration-result p')?.textContent).toBe('checkIn.checkedIn');
    expect(element.querySelector('.registration-result.error')).toBeNull();
    expect(notes(element)).toEqual([]);

    element.querySelector<HTMLButtonElement>('app-button.undo button')?.click();
    const undo = http.expectOne('/api/check-in/undo');
    expect(undo.request.body).toEqual({ input: '4' });
    undo.flush({ participantId: 4, name: 'Kaptajnen' });
    fixture.detectChanges();

    expect(element.querySelector('.registration-result p')?.textContent).toBe('checkIn.undone');
    // The previous system hides "Undo" after an undo
    expect(element.querySelector('app-button.undo button')).toBeNull();
  });

  it('says what the participant owes, that they sleep at Fastaval and that they are under 18', async () => {
    const { fixture, component, element } = await render();

    component.userId = '4';
    component.checkIn();
    http.expectOne('/api/check-in').flush({ ...result, balance: 150, sleepsOnPremises: true, isUnder18: true });
    fixture.detectChanges();

    expect(notes(element)).toEqual([
      ['money', 'checkIn.owes'],
      ['sleeps', 'checkIn.sleeps'],
      ['under18', 'checkIn.under18'],
    ]);
  });

  it('says what the participant gets back', async () => {
    const { fixture, component, element } = await render();

    component.userId = '4';
    component.checkIn();
    http.expectOne('/api/check-in').flush({ ...result, balance: -150 });
    fixture.detectChanges();

    expect(notes(element)).toEqual([['money', 'checkIn.refund']]);
  });

  it('says "Intet id indtastet" without asking the API', async () => {
    const { fixture, component, element } = await render();

    component.checkIn();
    fixture.detectChanges();

    expect(element.querySelector('.registration-result.error')?.textContent).toContain(
      'checkIn.error checkIn.errors.noInput',
    );
    expect(element.querySelector('app-button.undo button')).toBeNull();
  });

  it.each([
    ['noInput', 400, 'noId'],
    ['notFound', 404, 'notFound'],
    ['alreadyCheckedIn', 409, 'alreadyCheckedIn'],
    ['annulled', 409, 'annulled'],
    ['somethingElse', 500, 'unknown'],
  ])('shows why a check-in was refused (%s), and no "Undo"', async (reason, status, key) => {
    const { fixture, component, element } = await render();

    component.userId = '4';
    component.checkIn();
    http.expectOne('/api/check-in').flush({ reason, participantId: 4 }, { status, statusText: 'Refused' });
    fixture.detectChanges();

    expect(component.result()?.text).toBe(`checkIn.error checkIn.errors.${key}`);
    expect(element.querySelector('app-button.undo button')).toBeNull();
  });

  it('shows the same message whatever made "Undo" fail, like the previous system', async () => {
    const { component } = await render();

    component.userId = '4';
    component.checkIn();
    http.expectOne('/api/check-in').flush(result);
    component.undo();
    http.expectOne('/api/check-in/undo').flush({ reason: 'notFound' }, { status: 404, statusText: 'Not Found' });

    expect(component.result()?.text).toBe('checkIn.error checkIn.errors.undoFailed');
  });
});
