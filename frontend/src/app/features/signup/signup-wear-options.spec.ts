import { describe, expect, it } from 'vitest';
import type { SignupWearItem } from './participant-signup-api';
import {
  orderedWearAttributes,
  orderedWearItems,
  wearCompatibleAttributes,
  wearGroupChoices,
} from './signup-wear-options';

type Variant = SignupWearItem['variants'][number];
const attr = (id: number, da: string, en = da, position = id) => ({ id, name: { da, en }, position });
const item = (variants: Variant[]): SignupWearItem => ({
  id: 1,
  name: { da: 'Trøje', en: 'Shirt' },
  description: { da: '', en: '' },
  position: 0,
  prices: [],
  maxOrder: 1,
  isRequired: false,
  variants,
  images: [],
});
const black = attr(1, 'Sort', 'Black');
const green = attr(2, 'Flaskegrøn', 'Bottle green');
const small = attr(10, 'S');
const medium = attr(12, 'M');
const huge = attr(11, '6XL');
const variants: Variant[] = [
  {
    variant: 17,
    kinds: [
      { kind: 'Color', attributes: [black] },
      { kind: 'Size', attributes: [small, medium, huge] },
    ],
  },
  {
    variant: 3,
    kinds: [
      { kind: 'Color', attributes: [green] },
      { kind: 'Size', attributes: [small, medium] },
    ],
  },
];

describe('participant wear variant presentation', () => {
  it('uses the single fixed distinguishing color; preserves actual group IDs', () => {
    expect(wearGroupChoices(item(variants), 'da')).toEqual({
      kind: 'Color',
      label: 'Farve',
      options: [
        { variant: 17, label: 'Sort' },
        { variant: 3, label: 'Flaskegrøn' },
      ],
    });
    expect(wearGroupChoices(item(variants), 'en').options.map(o => o.label)).toEqual(['Black', 'Bottle green']);
  });
  it('orders child ages and apparel sizes naturally without changing IDs or guessing unknown labels', () => {
    const group = {
      kind: 'Size' as const,
      attributes: [
        attr(4, 'Barn (10 år)', 'Child (10 years)'),
        attr(3, 'Barn (1 år)', 'Child (1 year)'),
        huge,
        attr(5, 'Barn (4 år)', 'Child (4 years)'),
        attr(15, 'XXS'),
        attr(16, 'XS'),
        small,
        medium,
        attr(18, 'L'),
        attr(19, 'XL'),
        attr(20, 'XXL'),
        attr(21, '3XL'),
        attr(2, 'Special'),
      ],
    };
    for (const lang of ['da', 'en'] as const)
      expect(orderedWearAttributes(group, lang).map(a => a.id)).toEqual([
        3, 5, 4, 15, 16, 10, 12, 18, 19, 20, 21, 11, 2,
      ]);
  });
  it('keeps only valid IDs; auto-selects sole values; no default when multiple sizes', () => {
    expect(wearCompatibleAttributes(variants[0], {})).toEqual({ color: 1 });
    expect(wearCompatibleAttributes(variants[1], { color: 1, size: 11, design: 999 })).toEqual({ color: 2 });
    expect(wearCompatibleAttributes(variants[1], { color: 1, size: 12 })).toEqual({ color: 2, size: 12 });
    expect(wearCompatibleAttributes(undefined, { color: 1 })).toEqual({});
  });
  it('describes overlapping groups and gives duplicate labels explicit unique fallback', () => {
    const overlap: Variant[] = [
      {
        variant: 42,
        kinds: [
          { kind: 'Color', attributes: [black, green] },
          { kind: 'Size', attributes: [small, medium] },
        ],
      },
      {
        variant: 9,
        kinds: [
          { kind: 'Color', attributes: [black, green] },
          { kind: 'Size', attributes: [medium, huge] },
        ],
      },
      {
        variant: 8,
        kinds: [
          { kind: 'Color', attributes: [black, green] },
          { kind: 'Size', attributes: [medium, huge] },
        ],
      },
    ];
    const choices = wearGroupChoices(item(overlap), 'en');
    expect(choices.options.map(o => o.variant)).toEqual([42, 9, 8]);
    expect(choices.options[0].label).toContain('Size: S / M');
    expect(choices.options[1].label).toContain('Size: M / 6XL');
    expect(new Set(choices.options.map(o => o.label)).size).toBe(3);
    expect(choices.options[1].label).toContain('Variant 2');
    expect(choices.options[2].label).toContain('Variant 3');
  });
  it('orders available products by localized name, not configured position', () => {
    const products = [
      { ...item([]), id: 3, name: { da: 'Årstrøje', en: 'Annual shirt' } },
      { ...item([]), id: 2, name: { da: 'Krus', en: 'Mug' } },
    ];
    expect(orderedWearItems(products, 'da').map(p => p.id)).toEqual([2, 3]);
    expect(orderedWearItems(products, 'en').map(p => p.id)).toEqual([3, 2]);
  });
});
