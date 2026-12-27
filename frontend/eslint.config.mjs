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
  {
    files: ['src/app/features/hero-force/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|resources/rooms|participants|check-in|tickets|resources/food|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/activities/**/*.ts', 'src/app/features/runs/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'hero-force|resources/rooms|participants|check-in|tickets|resources/food|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/resources/rooms/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|participants|check-in|tickets|resources/food|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/participants/**/*.ts', 'src/app/features/id-cards/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|check-in|tickets|resources/food|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/check-in/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|participants|tickets|resources/food|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/**/*.ts'],
    ignores: [
      'src/app/features/{activities,runs,hero-force,resources/rooms,resources/food,participants,id-cards,check-in,tickets,wear,lodging,signup,payments,organizer-areas,finance,sales-outlets,boardgames,scenario-voting,boardgame-voting,annual-calendar,communications}/**',
      '**/*.spec.ts',
      '**/*.test.ts',
    ],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'participants|check-in|id-cards|tickets|resources/food|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/tickets/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|participants|check-in|signup|resources/food|wear|lodging|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/resources/food/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|participants|check-in|tickets|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/wear/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/lodging/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/signup/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|lodging|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/payments/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|lodging|signup|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/organizer-areas/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|lodging|signup|payments|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/finance/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|lodging|signup|payments|organizer-areas|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/sales-outlets/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|lodging|signup|payments|organizer-areas|finance|boardgames|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/boardgames/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|scenario-voting|boardgame-voting|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/{scenario-voting,boardgame-voting}/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|annual-calendar|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/annual-calendar/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|communications',
            ),
          ],
        },
      ],
    },
  },
  {
    files: ['src/app/features/communications/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/*.test.ts'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            sharedUiImport,
            featureImport(
              'activities|runs|hero-force|resources/rooms|resources/food|participants|check-in|tickets|wear|lodging|signup|payments|organizer-areas|finance|sales-outlets|boardgames|scenario-voting|boardgame-voting|annual-calendar',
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
