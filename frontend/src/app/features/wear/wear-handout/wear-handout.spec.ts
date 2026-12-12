import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WearHandoutReview } from '@shared/types';
import { WearHandoutComponent } from './wear-handout';

const review: WearHandoutReview = {
  participantId: 4,
  name: 'Kaptajnen',
  revision: 'reviewed',
  items: [
    {
      id: 33,
      name: 'T-shirt',
      amount: 2,
      isReceived: false,
      attributes: [
        { kind: 'Color', name: 'Sort' },
        { kind: 'Size', name: 'M' },
      ],
    },
    { id: 34, name: 'Kasket', amount: 1, isReceived: false, attributes: [] },
  ],
};

const issued: WearHandoutReview = {
  ...review,
  revision: 'issued',
  items: review.items.map(line => ({ ...line, isReceived: true })),
};

describe('reviewed wear handout', () => {
  let http: HttpTestingController;
  const endpoint = '/api/wear-handout';

  afterEach(() => http.verify());

  const render = async () => {
    await TestBed.configureTestingModule({
      imports: [WearHandoutComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(WearHandoutComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(request => request.flush({}));
    const element = fixture.nativeElement as HTMLElement;
    const dialog = element.querySelector('dialog');
    if (!dialog) throw new Error('No handout confirmation dialog');
    // jsdom does not implement the modal top layer.
    const open = vi.fn(() => dialog.setAttribute('open', ''));
    const close = vi.fn(() => dialog.removeAttribute('open'));
    Object.assign(dialog, { showModal: open, close });
    return { fixture, component: fixture.componentInstance, element, dialog, open };
  };

  function click(element: HTMLElement, selector: string): void {
    const button = element.querySelector<HTMLButtonElement>(selector);
    if (!button) throw new Error('No button for ' + selector);
    button.click();
  }

  it.each(['submit button', 'scanner enter'])('looks up without recording via %s', async mode => {
    const { fixture, element, open } = await render();
    const input = element.querySelector<HTMLInputElement>('#user-id');
    if (!input) throw new Error('No scanner input');
    input.value = '00004';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    if (mode === 'submit button') {
      click(element, '.lookup button');
    } else {
      const form = element.querySelector('form');
      if (!form) throw new Error('No scan form');
      form.dispatchEvent(new Event('submit', { cancelable: true, bubbles: true }));
    }

    const request = http.expectOne({ method: 'POST', url: endpoint + '/review' });
    expect(request.request.body).toEqual({ input: '00004' });
    request.flush(review);
    fixture.detectChanges();
    const lines = [...element.querySelectorAll('.items li')].map(line => line.textContent);
    expect(lines[0]).toContain('T-shirt');
    expect(lines[0]).toContain('Sort');
    expect([...element.querySelectorAll('.items li:first-child dd')].map(value => value.textContent)).toEqual([
      'Sort',
      'M',
    ]);
    expect(lines[0]).toContain('2 wear.handout.pieces');
    expect(lines[1]).toContain('Kasket');
    expect(open).not.toHaveBeenCalled();
    http.expectNone(endpoint);
    http.expectNone(endpoint + '/confirm');

    click(element, '.review-confirm button');
    fixture.detectChanges();
    expect(open).toHaveBeenCalledOnce();
    click(element, '.cancel-dialog');
    fixture.detectChanges();
    http.expectNone(endpoint + '/confirm');
    expect(element.querySelector('dialog[open]')).toBeNull();
    expect(element.querySelector('.review')?.textContent).toContain('Kaptajnen');
  });

  it('records only after explicit modal confirmation and reviews undo separately', async () => {
    const { fixture, component, element } = await render();
    component.userId = '4';
    component.lookup();
    http.expectOne(endpoint + '/review').flush(review);
    fixture.detectChanges();
    click(element, '.review-confirm button');
    fixture.detectChanges();
    click(element, '.decide button');
    const record = http.expectOne({ method: 'POST', url: endpoint + '/confirm' });
    expect(record.request.body).toEqual({ participantId: 4, revision: 'reviewed' });
    record.flush(issued);
    fixture.detectChanges();
    expect(element.querySelector('.last')?.textContent).toContain('wear.handout.marked');
    expect(component.userId).toBe('');
    click(element, '.undo button');
    fixture.detectChanges();
    http.expectNone(endpoint + '/confirm/undo');

    click(element, '.decide button');
    const undo = http.expectOne(endpoint + '/confirm/undo');
    expect(undo.request.body).toEqual({ participantId: 4, revision: 'issued' });
    undo.flush({ ...review, revision: 'returned' });
    fixture.detectChanges();
    expect(element.querySelector('.last')?.textContent).toContain('wear.handout.undone');
    expect(element.querySelector('.undo')).toBeNull();
  });

  it('shows already issued lines without offering a second confirmation', async () => {
    const { fixture, component, element } = await render();
    component.userId = '4';
    component.lookup();
    http.expectOne(endpoint + '/review').flush(issued);
    fixture.detectChanges();
    expect(element.querySelector('.items li.issued')).not.toBeNull();
    expect(element.querySelector('.notice.error')?.textContent).toContain('wear.handout.cannotConfirm');
    expect(element.querySelector('.review-confirm')).toBeNull();
    component.openConfirmation('confirm');
    component.decide();
    http.expectNone(endpoint + '/confirm');
  });

  it('requires a fresh lookup after conflicting changes and does not retry automatically', async () => {
    const { fixture, component, element } = await render();
    component.userId = '4';
    component.lookup();
    http.expectOne(endpoint + '/review').flush(review);
    component.openConfirmation('confirm');
    component.decide();
    http.expectOne(endpoint + '/confirm').flush({ reason: 'reviewChanged' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(element.querySelector('[role=alert]')?.textContent).toContain('wear.handout.errors.reviewChanged');
    expect(element.querySelector('.items')).toBeNull();
    expect(component.userId).toBe('4');
    component.decide();
    http.expectNone(endpoint + '/confirm');
  });

  it('clears the previous review when a new number is typed', async () => {
    const { component } = await render();
    component.userId = '4';
    component.lookup();
    http.expectOne(endpoint + '/review').flush(review);
    component.scanChanged('5');
    component.openConfirmation('confirm');
    component.decide();
    http.expectNone(endpoint + '/confirm');
  });

  it('shows lookup validation or the server refusal without an undo action', async () => {
    const { fixture, component, element } = await render();
    component.lookup();
    http.expectNone(endpoint + '/review');
    fixture.detectChanges();
    expect(element.querySelector('[role=alert]')?.textContent).toContain('wear.handout.errors.noInput');

    component.userId = '4';
    component.lookup();
    http
      .expectOne(endpoint + '/review')
      .flush({ reason: 'notCheckedIn', participantId: 4 }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(element.querySelector('[role=alert]')?.textContent).toContain('wear.handout.errors.notCheckedIn');
    expect(element.querySelector('.undo')).toBeNull();
  });
});
