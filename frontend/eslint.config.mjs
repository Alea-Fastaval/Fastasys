import eslint from '@eslint/js';
import angular from 'angular-eslint';
import { defineConfig } from 'eslint/config';
import tseslint from 'typescript-eslint';

const sharedUiImport = {
  group: ['ng-zorro-antd', 'ng-zorro-antd/**'],
  message: 'Use a Fastasys shared UI component or service.',
};

// Pilot: activity screens and runs belong to one capability. Cross-feature
// imports go through a deliberate public-api entry, not private files.
const featureImport = (features, allowPublicApi = true) => ({
  regex: `^(?:@features/|(?:\\.\\./)+(?:features/)?)(?:${features})(?:$|/${
    allowPublicApi ? '(?!public-api(?:\\.ts)?$)' : ''
  })`,
  message: 'Use the public feature API or a shared capability.',
});

// Each owner may import its own private files. Other migrated features
// expose only their public API. The id-cards migration belongs to participants;
// its former import path is still guarded only on the legacy route boundary.
const featureOwners = [
  ['activities', 'runs'],
  ['hero-force'],
  ['resources/rooms'],
  ['participants', 'id-cards'],
  ['check-in'],
  ['tickets'],
  ['resources/food'],
  ['wear'],
  ['lodging'],
  ['signup'],
  ['payments'],
  ['organizer-areas'],
  ['finance'],
  ['sales-outlets'],
  ['boardgames'],
  ['scenario-voting', 'boardgame-voting'],
  ['annual-calendar'],
  ['communications'],
];

const testFiles = ['**/*.spec.ts', '**/*.test.ts'];
const ownedPaths = featureOwners.flat();
const guardedPaths = ownedPaths.filter(path => path !== 'id-cards');
const featureBoundary = owned => ({
  files: owned.map(path => `src/app/features/${path}/**/*.ts`),
  ignores: testFiles,
  rules: {
    'no-restricted-imports': [
      'error',
      { patterns: [sharedUiImport, featureImport(guardedPaths.filter(path => !owned.includes(path)).join('|'))] },
    ],
  },
});

export default defineConfig(
  {
    files: ['src/**/*.ts'],
    extends: [
      eslint.configs.recommended,
      angular.configs.tsRecommended,
      tseslint.configs.strict,
      tseslint.configs.stylistic,
      tseslint.configs.recommendedTypeChecked,
      {
        languageOptions: {
          parserOptions: {
            projectService: true,
            tsconfigRootDir: import.meta.dirname,
          },
        },
      },
    ],
    processor: angular.processInlineTemplates,
    rules: {
      '@angular-eslint/prefer-signals': [
        'error',
        { preferInputSignals: true, preferQuerySignals: true, preferReadonlySignalProperties: true },
      ],
      '@angular-eslint/prefer-output-emitter-ref': 'error',
      '@angular-eslint/prefer-inject': 'error',
      '@typescript-eslint/unbound-method': 'off',
      '@typescript-eslint/no-unused-vars': 'error',
      '@typescript-eslint/no-explicit-any': 'off',
      '@typescript-eslint/prefer-readonly': 'error',
      '@typescript-eslint/no-unsafe-assignment': 'off',
      '@typescript-eslint/no-unsafe-call': 'off',
      '@typescript-eslint/no-floating-promises': 'off',
      '@typescript-eslint/no-useless-constructor': 'warn',
      '@typescript-eslint/no-unsafe-member-access': 'off',
      '@typescript-eslint/no-unsafe-enum-comparison': 'off',
      '@typescript-eslint/prefer-promise-reject-errors': 'off',
      '@typescript-eslint/explicit-member-accessibility': [
        'error',
        {
          accessibility: 'explicit',
          ignoredMethodNames: ['ngOnInit', 'ngAfterViewInit', 'ngOnDestroy', 'ngOnChanges'],
          overrides: { constructors: 'off', properties: 'off' },
        },
      ],
      'no-unused-vars': 'off',
      'no-console': ['warn', { allow: ['warn', 'error'] }],
      'no-duplicate-imports': 'error',
    },
  },
  {
    files: ['src/app/**/*.ts'],
    ignores: ['src/app/shared/**', 'src/app/app.config.ts', '**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [sharedUiImport],
        },
      ],
    },
  },
  ...featureOwners.map(featureBoundary),
  {
    files: ['src/app/features/**/*.ts'],
    ignores: [...ownedPaths.map(path => `src/app/features/${path}/**`), ...testFiles],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          // Existing unmigrated consumers of the initial pilot retain their
          // former imports; new module boundaries still require a public API.
          patterns: [
            sharedUiImport,
            featureImport(
              ownedPaths
                .filter(path => !['activities', 'runs', 'hero-force', 'resources/rooms'].includes(path))
                .join('|'),
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/shared/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            featureImport('activities|runs|hero-force|resources/rooms|tickets|resources/food', false),
            featureImport(
              'lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/**/*.html'],
    extends: [...angular.configs.templateRecommended, ...angular.configs.templateAccessibility],
    rules: {
      // NG Zorro label directives and app-select render their own native controls.
      '@angular-eslint/template/label-has-associated-control': [
        'error',
        {
          controlComponents: ['app-input', 'app-select', 'app-date-picker', 'app-time-picker'],
          labelComponents: [
            { selector: 'label', inputs: ['for', 'htmlFor', 'nz-radio', 'nz-radio-button', 'nz-checkbox'] },
          ],
        },
      ],
      '@angular-eslint/template/no-negated-async': 'error',
      '@angular-eslint/template/prefer-self-closing-tags': 'error',
      '@angular-eslint/template/prefer-control-flow': 'error',
      '@angular-eslint/template/interactive-supports-focus': 'off',
      '@angular-eslint/template/click-events-have-key-events': 'off',
    },
  },
  {
    files: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {},
  },
);
