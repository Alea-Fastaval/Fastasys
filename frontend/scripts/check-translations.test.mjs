import { deepEqual, equal, throws } from 'node:assert/strict';
import { test } from 'node:test';
import {
  compareTranslations,
  flattenTranslations,
  isProductionSource,
  scanTranslationSource,
} from './check-translations.mjs';

test('key order is irrelevant, but the same key must be a leaf in both languages', () => {
  const da = { nav: { overview: 'Oversigt', profile: 'Profil' } };
  const en = { nav: { profile: 'Profile', overview: 'Overview' } };
  const references = new Set(['nav.overview', 'nav.profile']);
  const result = compareTranslations(da, en, references);
  deepEqual(Object.values(result).flat(), []);

  const changedEn = { nav: { start: 'Start', overview: { desktop: 'Overview' } } };
  const changed = compareTranslations(da, changedEn, references);
  deepEqual(changed.missingInDa, ['nav.overview.desktop', 'nav.start']);
  deepEqual(changed.missingInEn, ['nav.overview', 'nav.profile']);
  throws(() => flattenTranslations({ nav: { invalid: ['Invalid'] } }), /nav\.invalid/);
});

test('one literal or tracked dynamic entry does not make sibling keys look used', () => {
  const both = { nav: { active: 'Active', draft: 'Draft', obsolete: 'Obsolete' } };
  const result = compareTranslations(
    both,
    both,
    new Set(['nav.active']),
    new Set(['nav.missing']),
    new Set(['nav.draft', 'nav.removed']),
  );
  deepEqual(result.unused, ['nav.obsolete']);
  deepEqual(result.missingInBoth, ['nav.missing']);
  deepEqual(result.staleDynamic, ['nav.removed']);
});

test('scans runtime TypeScript references and direct translation calls, not comments or types', () => {
  const source = `
    // 'nav.comment'
    type Old = 'nav.typeOnly';
    const settings = { label: 'nav.active' };
    const f = () => this.i18n.translate(open ? 'nav.edit' : 'nav.view');
    this.notifications.showTranslated('error', 'nav.error');
    const label = 'nav.status.' + status;
    const token = \`nav.token.\${result}\`;
  `;
  const scan = scanTranslationSource(source, 'feature.ts');
  deepEqual([...scan.references], ['nav.active', 'nav.edit', 'nav.view', 'nav.error']);
  deepEqual([...scan.required], ['nav.edit', 'nav.view', 'nav.error']);
  deepEqual([...scan.prefixes], ['nav.status.', 'nav.token.']);
});

test('scans external and inline Angular templates, ignoring comments', () => {
  const template = `<!-- {{ 'nav.comment' | translate }} -->
  @if (show()) {
    <a [title]="'nav.title' | translate">{{ ('nav.state.' + state) | translate }}</a>
  }`;
  for (const [source, path] of [
    [template, 'feature.html'],
    [`const c = { template: \`${template}\` };`, 'feature.ts'],
  ]) {
    const scan = scanTranslationSource(source, path);
    deepEqual([...scan.references], ['nav.title']);
    deepEqual([...scan.required], ['nav.title']);
    deepEqual([...scan.prefixes], ['nav.state.']);
  }
});

test('a key only mentioned in test fixtures, specs or locale JSON is not referenced', () => {
  for (const path of [
    'src/app.spec.ts',
    'src/app.test.ts',
    'src/test-providers.ts',
    'src/test-setup.ts',
    'src/app/fixtures/demo.html',
    'src\\app\\fixtures\\demo.html',
    'src/app/testing/demo.ts',
    'public/assets/i18n/da.json',
  ]) {
    equal(isProductionSource(path), false, path);
  }
  equal(isProductionSource('src/app/routes.ts'), true);
  equal(isProductionSource('src/app/sample.html'), true);
});
