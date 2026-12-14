import { SimpleChanges } from '@angular/core';

/** Forward one Angular input change batch after the adapter has assigned the vendor inputs. */
export function forwardInputChanges(
  changes: SimpleChanges,
  names: Readonly<Record<string, string>>,
  onChanges: (mapped: SimpleChanges) => void,
): void {
  const mapped: SimpleChanges = {};
  for (const [name, property] of Object.entries(names)) {
    if (changes[name]) mapped[property] = changes[name];
  }
  if (Object.keys(mapped).length) onChanges(mapped);
}
