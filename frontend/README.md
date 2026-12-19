# Fastasys

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 20.3.9.

## Development server

To start a local development server, run:

```bash
ng serve
```

Once the server is running, open your browser and navigate to `http://localhost:4200/`. The application will automatically reload whenever you modify any of the source files.

## Code scaffolding

Angular CLI includes powerful code scaffolding tools. To generate a new component, run:

```bash
ng generate component component-name
```

For a complete list of available schematics (such as `components`, `directives`, or `pipes`), run:

```bash
ng generate --help
```

## Building

To build the project run:

```bash
ng build
```

This will compile your project and store the build artifacts in the `dist/` directory. By default, the production build optimizes your application for performance and speed.

## Running unit tests

To execute unit tests with the [Karma](https://karma-runner.github.io) test runner, use the following command:

```bash
ng test
```

## Running end-to-end tests

For end-to-end (e2e) testing, run:

```bash
ng e2e
```

Angular CLI does not come with an end-to-end testing framework by default. You can choose one that suits your needs.

## Additional Resources

For more information on using the Angular CLI, including detailed command references, visit the [Angular CLI Overview and Command Reference](https://angular.dev/tools/cli) page.

### Translation checks

`npm run test:i18n` checks the Danish and English JSON catalogs. It also runs before the existing
`npm test` command, so the existing CI test job enforces both checks without changing the Angular/Vitest runner.

- Both catalogs must contain the same nested string keys. Key order does not matter.
- A translation key must be referenced in production TypeScript or an Angular template. Tests, fixtures,
  comments and the translation files themselves do not count as usage. A literal passed directly to
  `translate`, the `translate` pipe or `showTranslated` must exist even if missing from both files.
- Prefer complete literal keys in code, including maps of finite choices. For a key constructed from an
  enum, an API value, or another dynamic suffix, add only the exact suffix to
  [the dynamic key manifest](scripts/translation-dynamic-keys.json), next to the file that constructs the
  prefix. For instance, the permission catalog looks up `access.named.` plus the API privilege key.
  The check requires a live prefix in the declared source file and flags manifest keys absent from the
  catalogs. When changing a dynamic producer, update the exact suffixes too; the check does not execute
  the API to discover its values or treat a whole namespace as used.
