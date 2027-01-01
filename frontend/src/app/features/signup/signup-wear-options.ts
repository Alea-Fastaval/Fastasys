import type { SignupLanguage, SignupWearItem } from './participant-signup-api';

type Variant = SignupWearItem['variants'][number];
type Kind = Variant['kinds'][number]['kind'];
type Attribute = Variant['kinds'][number]['attributes'][number];
interface Labels {
  da?: string | null;
  en?: string | null;
}
const kinds: readonly Kind[] = ['Model', 'Design', 'Color', 'Size'];

export function wearOptionLabel(name: Labels | undefined, lang: SignupLanguage): string {
  return name?.[lang] || name?.[lang === 'da' ? 'en' : 'da'] || '';
}

export function wearKindLabel(kind: Kind, lang: SignupLanguage): string {
  const labels: Record<Kind, [string, string]> = {
    Model: ['Model', 'Model'],
    Design: ['Design', 'Design'],
    Color: ['Farve', 'Color'],
    Size: ['Størrelse', 'Size'],
  };
  return labels[kind][lang === 'da' ? 0 : 1];
}

// The imported catalogue's positions are alphabetical in places. Recognize actual child-age
// and apparel sizes; never guess a size from its database ID. Unknown sizes keep catalogue order.
function sizeRank(label: string): [number, number] {
  const age = label.match(/(\d+)\s*(?:[-–]\s*\d+\s*)?(?:år|years?|yrs?)\b/i);
  if (age) return [0, Number(age[1])];
  const size = label.trim().toUpperCase().replace(/\s+/g, '');
  if (size === 'S' || size === 'M' || size === 'L') return [1, ['S', 'M', 'L'].indexOf(size)];
  const small = size.match(/^(X+|\d+X)S$/);
  if (small) return [1, -(Number.parseInt(small[1], 10) || small[1].length)];
  const large = size.match(/^(X+|\d+X)L$/);
  if (large) return [1, 2 + (Number.parseInt(large[1], 10) || large[1].length)];
  return [2, 0];
}

export function orderedWearAttributes(group: Variant['kinds'][number], lang: SignupLanguage): Attribute[] {
  const collator = new Intl.Collator(lang, { numeric: true, sensitivity: 'base' });
  return [...group.attributes].sort((a, b) => {
    if (group.kind === 'Size') {
      const aRank = sizeRank(wearOptionLabel(a.name, lang));
      const bRank = sizeRank(wearOptionLabel(b.name, lang));
      const rank = aRank[0] - bRank[0] || aRank[1] - bRank[1];
      if (rank) return rank;
    }
    return (
      a.position - b.position ||
      collator.compare(wearOptionLabel(a.name, lang), wearOptionLabel(b.name, lang)) ||
      a.id - b.id
    );
  });
}

export function orderedWearItems(items: SignupWearItem[], lang: SignupLanguage): SignupWearItem[] {
  const collator = new Intl.Collator(lang, { numeric: true, sensitivity: 'base' });
  return [...items].sort(
    (a, b) => collator.compare(wearOptionLabel(a.name, lang), wearOptionLabel(b.name, lang)) || a.id - b.id,
  );
}

export interface WearGroupChoices {
  label: string;
  kind?: Kind;
  options: { variant: number; label: string }[];
}

export function wearGroupChoices(item: SignupWearItem, lang: SignupLanguage): WearGroupChoices {
  const variantLabel = 'Variant';
  const groups = item.variants;
  const attributes = (group: Variant, kind: Kind) => group.kinds.find(row => row.kind === kind);
  const values = (group: Variant, kind: Kind) => {
    const row = attributes(group, kind);
    return row ? orderedWearAttributes(row, lang).map(a => wearOptionLabel(a.name, lang) || `#${a.id}`) : [];
  };
  const unique = (labels: string[]) => new Set(labels).size === groups.length;
  // A single distinguishing fixed attribute makes the selector itself a meaningful field (e.g. Color or Model).
  const kind =
    groups.length > 1
      ? kinds.find(
          k => groups.every(group => values(group, k).length === 1) && unique(groups.map(group => values(group, k)[0])),
        )
      : undefined;
  if (kind) {
    return {
      kind,
      label: wearKindLabel(kind, lang),
      options: groups.map(group => ({ variant: group.variant, label: values(group, kind)[0] })),
    };
  }
  // For overlapping/multi-value groups, show the varying real attributes, including size if
  // needed to distinguish groups. A duplicate translated label must never collapse an option.
  const varying = (ks: readonly Kind[]) =>
    ks.filter(k => new Set(groups.map(group => JSON.stringify(values(group, k)))).size > 1);
  const labelFor = (group: Variant, ks: Kind[]) =>
    ks
      .flatMap(k => {
        const opts = values(group, k);
        return opts.length ? [`${wearKindLabel(k, lang)}: ${opts.join(' / ')}`] : [];
      })
      .join(' · ');
  let described = varying(kinds.filter(k => k !== 'Size'));
  if (!unique(groups.map(group => labelFor(group, described)))) described = varying(kinds);
  if (!described.length) described = kinds.filter(k => groups.some(group => values(group, k).length));
  const labels = groups.map(group => labelFor(group, described));
  return {
    label: variantLabel,
    options: groups.map((group, index) => ({
      variant: group.variant,
      label:
        !labels[index] || labels.filter(label => label === labels[index]).length > 1
          ? [labels[index], `${variantLabel} ${index + 1}`].filter(Boolean).join(' · ')
          : labels[index],
    })),
  };
}

// Exact ID choices are the API contract. Keep compatible choices across group changes,
// clear incompatible ones, and only infer a required attribute if it has exactly one option.
export function wearCompatibleAttributes(
  variant: Variant | undefined,
  previous: Record<string, number>,
): Record<string, number> {
  const result: Record<string, number> = {};
  for (const kind of variant?.kinds ?? []) {
    const key = kind.kind.toLowerCase();
    const existing = previous[key];
    if (kind.attributes.length === 1) result[key] = kind.attributes[0].id;
    else if (kind.attributes.some(a => a.id === existing)) result[key] = existing;
  }
  return result;
}
