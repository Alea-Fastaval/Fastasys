import { describe, expect, it } from 'vitest';
import { lineNet } from './budget-scenarios';

describe('Budget scenario calculation', () => {
  it('uses the entered total deduction, exact øre and signed expenses', () => {
    expect(lineNet('income', { quantity: 20, price: 125.25, discount: 30.3 })).toBe(247470);
    expect(lineNet('expense', { quantity: 3, price: 0.1, discount: 0 })).toBe(-30);
    expect(lineNet('income', { quantity: 20, price: 40, discount: 800 })).toBe(0);
  });

  it('rejects invalid quantities, excessive discounts and invalid precision', () => {
    expect(lineNet('income', { quantity: 1.5, price: 50, discount: 0 })).toBeNull();
    expect(lineNet('income', { quantity: 1, price: 50, discount: 51 })).toBeNull();
    expect(lineNet('income', { quantity: 1, price: 4.001, discount: 0 })).toBeNull();
    expect(lineNet('expense', { quantity: 1, price: 5, discount: 1 })).toBeNull();
  });
});
