import { describe, expect, it } from 'vitest';
import { calculateScenario } from './festival-economy';

describe('Economy scenario calculation', () => {
  it('uses exact øre, separates expenses, and discounts only the selected quantity', () => {
    expect(
      calculateScenario([
        { kind: 'income', quantity: 20, price: 125.25, discountKind: 'youth', discount: 10.1, discountedQuantity: 3 },
        { kind: 'expense', quantity: 3, price: 0.1, discountKind: 'none', discount: 0, discountedQuantity: 0 },
      ]),
    ).toBe(2474.4);
  });

  it('rejects invalid quantities, overlapping counts, and discounts larger than price', () => {
    const line = {
      kind: 'income',
      quantity: 10,
      price: 50,
      discountKind: 'alea',
      discount: 5,
      discountedQuantity: 0,
    } as const;
    expect(calculateScenario([{ ...line, quantity: 1.5 }])).toBeNull();
    expect(calculateScenario([{ ...line, discountedQuantity: 11 }])).toBeNull();
    expect(calculateScenario([{ ...line, discount: 51 }])).toBeNull();
    expect(calculateScenario([{ ...line, price: 4.001 }])).toBeNull();
  });
});
