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

describe('priceText: standard DKK currency formatting', () => {
  it('uses Danish kroner, grouping and two decimal places', () => {
    expect(priceText(450)).toBe('450,00\u00a0kr.');
    expect(priceText(0)).toBe('0,00\u00a0kr.');
    expect(priceText(1234)).toBe('1.234,00\u00a0kr.');
    expect(priceText(12500.5)).toBe('12.500,50\u00a0kr.');
  });

  it('formats negative and fractional amounts without negative zero', () => {
    expect(priceText(-150)).toBe('-150,00\u00a0kr.');
    expect(priceText(-0.5)).toBe('-0,50\u00a0kr.');
    expect(priceText(45.05)).toBe('45,05\u00a0kr.');
    expect(priceText(0.1 + 0.2)).toBe('0,30\u00a0kr.');
    expect(priceText(-1e-9)).toBe('0,00\u00a0kr.');
  });

  it('keeps DKK explicit with English grouping and decimals', () => {
    expect(priceText(1234.5, 'en')).toBe('DKK\u00a01,234.50');
    expect(priceText(-12.5, 'en')).toBe('-DKK\u00a012.50');
  });
});

describe('amountText (currency number without the unit)', () => {
  it('uses matching decimal and grouping rules', () => {
    expect(amountText(1234)).toBe('1.234,00');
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

  it('shows the totals and differences in order with the expected visual emphasis', async () => {
    const element = await render(price, 450);

    const rows = [...element.querySelectorAll('.price-breakdown tr')].map(rowText);
    expect(rows).toEqual([
      ['participants.price.originalPrice', 'DKK 900.00'],
      [],
      ['participants.price.entry', 'DKK 400.00'],
      ['participants.price.food', 'DKK 150.00'],
      ['participants.price.wear', 'DKK 200.00'],
      ['participants.price.activities', 'DKK 90.00'],
      ['participants.price.other', 'DKK 75.00'],
      ['participants.price.alea', 'DKK 50.00'],
      ['participants.price.signupTotal', 'DKK 965.00'],
      ['participants.price.amountPaid', 'DKK 450.00'],
      ['participants.price.signupDifference', 'DKK 515.00'],
      [],
      ['participants.price.unassignedActivities', 'DKK 60.00'],
      ['participants.price.checkInTotal', 'DKK 905.00'],
      ['participants.price.checkInDifference', 'DKK 455.00'],
    ]);

    const underlined = [...element.querySelectorAll('.price-breakdown tr.underline')].map(row => row.className);
    expect(underlined).toEqual([
      'alea underline',
      'signup-difference underline difference',
      'check-in-difference underline difference',
    ]);
  });

  it('shows an original price of 0 without a confirmed signup, like the previous system', async () => {
    const element = await render({ ...price, originalPrice: 0 }, 450);

    const rows = [...element.querySelectorAll('.price-breakdown tr')].map(rowText);
    expect(rows[0]).toEqual(['participants.price.originalPrice', 'DKK 0.00']);
    expect(rows.filter(row => row.length === 0).length).toBe(2);
  });

  it('shows øre in the language of the page', async () => {
    const element = await render(withØre, 450);
    // The tests start in English
    expect(element.querySelector('.food .amount')?.textContent?.trim()).toBe('DKK\u00a075.50');
    expect(element.querySelector('.signup-difference .amount')?.textContent?.trim()).toBe('DKK\u00a0440.50');

    TestBed.inject(TranslationService).setLanguage('da');
    fixture().detectChanges();

    expect(element.querySelector('.food .amount')?.textContent?.trim()).toBe('75,50\u00a0kr.');
    expect(element.querySelector('.check-in-total .amount')?.textContent?.trim()).toBe('830,50\u00a0kr.');
  });

  it('puts the check-in total and the amount paid into the label of the last line', async () => {
    const element = await render(withØre, 450, {
      participants: { price: { checkInDifference: 'Difference ved check-ind ({{total}} - {{paid}}):' } },
    });

    expect(element.querySelector('.check-in-difference td')?.textContent?.trim()).toBe(
      'Difference ved check-ind (830.50 - 450.00):',
    );
  });

  it('follows the amount paid when it changes, e.g. after Forudbetalt is edited on the page', async () => {
    const element = await render(price, 450);
    expect(element.querySelector('.signup-difference .amount')?.textContent?.trim()).toBe('DKK\u00a0515.00');

    fixture().componentRef.setInput('amountPaid', 965);
    fixture().detectChanges();

    expect(element.querySelector('.amount-paid .amount')?.textContent?.trim()).toBe('DKK\u00a0965.00');
    expect(element.querySelector('.signup-difference .amount')?.textContent?.trim()).toBe('DKK\u00a00.00');
  });
});
