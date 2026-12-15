import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { describe, afterEach, it, expect } from 'vitest';
import { ParticipantPrice } from '@shared/types';
import { TranslationService } from '@shared/services';
import { ParticipantPriceComponent, amountText, priceDifferences, priceText } from './participant-price';

// Totals as the API works them out (ParticipantPriceDto): 400 + 150 + 90 + 200 + 75 + 50 and the same with 30
const price: ParticipantPrice = {
  originalPrice: 900,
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

// Food prices with øre: 45.50 + 30 for food
const withØre: ParticipantPrice = { ...price, food: 75.5, signupTotal: 890.5, checkInTotal: 830.5 };

describe('priceText (an amount in the previous system Pris breakdown)', () => {
  it('shows whole kroner followed by DKK (the previous system: ",-"; changed 2026-11-21)', () => {
    expect(priceText(450)).toBe('450 DKK');
    expect(priceText(0)).toBe('0 DKK');
    // No thousands separator, like the previous system
    expect(priceText(12500)).toBe('12500 DKK');
  });

  it('keeps the minus of a negative amount', () => {
    expect(priceText(-150)).toBe('-150 DKK');
    expect(priceText(-0.5)).toBe('-0,50 DKK');
  });

  it('shows øre only when there are any, after the Danish or English decimal separator (agreed 2026-12-05)', () => {
    expect(priceText(45.5)).toBe('45,50 DKK');
    expect(priceText(45.05, 'da')).toBe('45,05 DKK');
    expect(priceText(45.5, 'en')).toBe('45.50 DKK');
    expect(priceText(450, 'en')).toBe('450 DKK');
  });

  it('rounds to øre, so sums show no floating-point noise', () => {
    expect(priceText(0.1 + 0.2)).toBe('0,30 DKK');
    expect(priceText(1010.5 - 1010.5 + 1e-9)).toBe('0 DKK');
  });
});

describe('amountText (an amount without DKK)', () => {
  it('is the amount of priceText', () => {
    expect(amountText(905)).toBe('905');
    expect(amountText(830.5)).toBe('830,50');
    expect(amountText(830.5, 'en')).toBe('830.50');
  });
});

describe('priceDifferences (the lines the previous system works out in its template)', () => {
  it('subtracts what the participant has paid from the totals', () => {
    expect(priceDifferences(price, 450)).toEqual({ signup: 515, unassignedActivities: 60, checkIn: 455 });
  });

  it('is negative when the participant has paid more than the total', () => {
    expect(priceDifferences(price, 1000).signup).toBe(-35);
    expect(priceDifferences(price, 1000).checkIn).toBe(-95);
  });

  it('is negative for activities when the participant was given more paid seats than they signed up for', () => {
    expect(priceDifferences({ ...price, signedUpActivities: 0, assignedActivities: 30 }, 0).unassignedActivities).toBe(
      -30,
    );
  });
});

describe('ParticipantPriceComponent', () => {
  let current: ComponentFixture<ParticipantPriceComponent> | undefined;
  const fixture = (): ComponentFixture<ParticipantPriceComponent> => {
    if (!current) throw new Error('Nothing rendered');
    return current;
  };
  const render = async (value: ParticipantPrice, amountPaid: number, dictionary: object = {}) => {
    await TestBed.configureTestingModule({
      imports: [ParticipantPriceComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    current = TestBed.createComponent(ParticipantPriceComponent);
    current.componentRef.setInput('price', value);
    current.componentRef.setInput('amountPaid', amountPaid);
    current.detectChanges();
    TestBed.inject(HttpTestingController)
      .match(req => req.url.startsWith('/assets/i18n/'))
      .forEach(req => req.flush(dictionary));
    current.detectChanges();
    return current.nativeElement as HTMLElement;
  };
  const rowText = (row: Element) =>
    [...row.querySelectorAll('td')].map(td => td.textContent?.replace(/\s+/g, ' ').trim()).filter(text => text);

  // TranslationService keeps the chosen language in localStorage
  afterEach(() => globalThis.localStorage?.removeItem('fastasys_lang'));

  it('shows the lines in the previous system order with the totals and differences', async () => {
    const element = await render(price, 450);

    const rows = [...element.querySelectorAll('.price-breakdown tr')].map(rowText);
    expect(rows).toEqual([
      ['participants.price.originalPrice', '900 DKK'],
      [],
      ['participants.price.entry', '400 DKK'],
      ['participants.price.food', '150 DKK'],
      ['participants.price.wear', '200 DKK'],
      ['participants.price.activities', '90 DKK'],
      ['participants.price.other', '75 DKK'],
      ['participants.price.alea', '50 DKK'],
      ['participants.price.signupTotal', '965 DKK'],
      ['participants.price.amountPaid', '450 DKK'],
      ['participants.price.signupDifference', '515 DKK'],
      [],
      ['participants.price.unassignedActivities', '60 DKK'],
      ['participants.price.checkInTotal', '905 DKK'],
      ['participants.price.checkInDifference', '455 DKK'],
    ]);
  });

  it('shows an original price of 0 without a confirmed signup, like the previous system', async () => {
    const element = await render({ ...price, originalPrice: 0 }, 450);

    const rows = [...element.querySelectorAll('.price-breakdown tr')].map(rowText);
    expect(rows[0]).toEqual(['participants.price.originalPrice', '0 DKK']);
    expect(rows.filter(row => row.length === 0).length).toBe(2);
  });

  it('shows øre in the language of the page', async () => {
    const element = await render(withØre, 450);
    // The tests start in English
    expect(element.querySelector('.food .amount')?.textContent?.trim()).toBe('75.50 DKK');
    expect(element.querySelector('.signup-difference .amount')?.textContent?.trim()).toBe('440.50 DKK');

    TestBed.inject(TranslationService).setLanguage('da');
    fixture().detectChanges();

    expect(element.querySelector('.food .amount')?.textContent?.trim()).toBe('75,50 DKK');
    expect(element.querySelector('.check-in-total .amount')?.textContent?.trim()).toBe('830,50 DKK');
  });

  it('underlines Alea and the differences, and highlights the differences, like the previous system', async () => {
    const element = await render(price, 450);

    const underlined = [...element.querySelectorAll('.price-breakdown tr.underline')].map(row => row.className);
    expect(underlined).toEqual([
      'alea underline',
      'signup-difference underline difference',
      'check-in-difference underline difference',
    ]);
  });

  it('puts the check-in total and the amount paid into the label of the last line', async () => {
    const element = await render(withØre, 450, {
      participants: { price: { checkInDifference: 'Difference ved check-ind ({{total}} - {{paid}}):' } },
    });

    expect(element.querySelector('.check-in-difference td')?.textContent?.trim()).toBe(
      'Difference ved check-ind (830.50 - 450):',
    );
  });

  it('follows the amount paid when it changes, e.g. after Forudbetalt is edited on the page', async () => {
    const element = await render(price, 450);
    expect(element.querySelector('.signup-difference .amount')?.textContent?.trim()).toBe('515 DKK');

    fixture().componentRef.setInput('amountPaid', 965);
    fixture().detectChanges();

    expect(element.querySelector('.amount-paid .amount')?.textContent?.trim()).toBe('965 DKK');
    expect(element.querySelector('.signup-difference .amount')?.textContent?.trim()).toBe('0 DKK');
  });
});
