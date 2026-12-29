# Fastasys

Fastasys is a Docker-first monorepo containing an ASP.NET Core API on .NET 10 and an Angular frontend. Docker is the only host prerequisite for the supported developer workflow: the Dev Container supplies .NET, Node.js, the Angular CLI, and EF Core tooling.

## Repository layout

- `backend/src/Fastasys.ApiService/` — ASP.NET Core API and its EF Core PostgreSQL migrations
- `backend/tests/Fastasys.Tests/` — API unit and integration tests
- `frontend/` — Angular single-page application
- `docker-compose.yml` — local PostgreSQL, migration job, API, and frontend stack
- `.devcontainer/` — the reproducible VS Code development environment

## Working on a feature

- [Architecture agreement](docs/architecture.md): modular monolith, vertical slices, domain-driven design, dependency inversion and Angular feature structure.
- [Implementation patterns](docs/implementation-patterns.md): concrete backend and frontend defaults.
- [Engineering standards](docs/engineering-standards.md): design conventions, test strategy and review checklist.
- [Fastaval domain guide](docs/fastaval-domain.md): terminology, responsibilities and where the main workflows belong.
- [Staff page guide](docs/staff-page-guide.md): page layout, shared controls and review checklist.
- [Economy rollout](docs/economy-rollout.md): what is implemented and what remains.

## Start locally

Install Docker Desktop (or a compatible Docker runtime), then run from the repository root:

```sh
docker compose up -d --build
```

The first start builds the images, starts PostgreSQL, applies the EF Core migrations once, then starts the API and frontend.

- Frontend: <http://localhost:4200>
- API: <http://localhost:8080>
- API documentation: <http://localhost:8080/scalar/v1>
- PostgreSQL: `localhost:5432`

Stop the stack with `docker compose down`. Add `-v` only when you deliberately want to remove the local PostgreSQL data volume. The former MySQL volume is not touched by this change and may be removed manually only if its old local data is no longer wanted.

The Compose defaults are development-only. Copy `.env.example` to `.env` and choose a local password before using anything beyond an isolated local environment:

```sh
cp .env.example .env
```

## Recommended: develop in a Dev Container

1. Install Docker Desktop and VS Code.
2. Install VS Code's **Dev Containers** extension.
3. Clone this repository and open its root folder in VS Code.
4. Run **Dev Containers: Reopen in Container**.
5. After setup completes, run `docker compose up --build` in the integrated terminal.

The Dev Container installs .NET 10, Node 26, project-local Angular tooling, and the pinned EF Core CLI tool. It also recommends C# Dev Kit, Angular, Docker, ESLint, Prettier, EditorConfig, YAML, and GitHub Actions support. Nothing needs to be installed globally on the host beyond Docker and the editor integration.

VS Code tasks are available through **Terminal: Run Task** for starting/stopping the stack and running backend or frontend checks.

## Work on an individual service

The normal stack command is preferred. If you need frontend hot reload, start the database and API first:

```sh
docker compose up postgres migrations api -d --build
```

Then, in another Dev Container terminal:

```sh
npm run start --prefix frontend
```

The Angular development server uses `frontend/proxy.conf.json` to send `/api` requests to the API.

For API-only work outside Compose, start PostgreSQL first, then run:

```sh
dotnet run --project backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj
```

Development startup applies pending migrations and seeds development data. Production does not do this; schema deployment is a distinct deployment responsibility.

## Database migrations

EF Core migrations are committed with their owning context. The legacy stream lives in `backend/src/Fastasys.ApiService/Data/Migrations/`; each of the 17 extracted domain projects owns subsequent migrations in its module directory and a separate history table. All contexts use the same PostgreSQL database and existing schema. The original API migration history is preserved for fresh installs and upgrades. Host read projections of module-owned tables are excluded from central migrations; new writes and schema changes belong to the owning module.

After changing the EF model, create and inspect a migration inside the Dev Container:

```sh
dotnet tool run dotnet-ef migrations add DescriptiveChangeName --context FastasysDbContext --project backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj --startup-project backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj
# Changes to the calendar model instead:
dotnet tool run dotnet-ef migrations add DescriptiveChangeName --context AnnualCalendarDbContext --project backend/src/Fastasys.Modules.AnnualCalendar/Fastasys.Modules.AnnualCalendar.csproj --startup-project backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj --output-dir Migrations
```

The single Compose migrations job runs the published API with `--migrate-database` and applies the legacy context first, followed by every registered module context in dependency order. Development startup and PostgreSQL test provisioning use the same registration order. Do not run only a module history on a fresh database; historical API migrations create its original tables. For an actual deployment pipeline, generate a reviewed idempotent SQL artifact or a migration bundle and run it as a dedicated job with a schema-deployment identity; do not grant the runtime API schema-changing permissions.

## Staging environment

The [runtime configuration inventory](docs/runtime-configuration.md) lists the supported Compose aliases, defaults, feature gates and a safe Coolify cleanup procedure.

Use the [staging deployment and verification runbook](docs/staging-environment.md) to create a private training installation pinned to the same release as production, with its own database and secrets.

## Initialize signup definitions in staging or production

The signup editor needs its form pages and configuration modules even while public registration is closed. Review the
versioned JSON under `backend/src/Fastasys.Modules.Signup/Data/Seed/Signup/` for the target event before publishing it:
the existing public signup API can read these definitions even while it refuses registration submissions.

After applying the database migrations, run the following one-time command using the matching API image, in the
target Compose project and with its configured environment:

```sh
docker compose -f docker-compose.coolify.yml run --rm --no-deps api --provision-signup-form
```

This imports only the embedded signup definitions. It does not configure or open registration, run migrations, or
create development users, participants, or other demo data. On a partial catalog, it reports missing definitions
and stops without writes. After comparing the stable keys and approving the missing content, explicitly opt in:

```sh
docker compose -f docker-compose.coolify.yml run --rm --no-deps api --provision-signup-form --add-missing
```

This adds only absent embedded keys. It leaves all existing content, revisions, and positions unchanged and appends
missing pages in their original relative order. Because this can restore a deliberately removed key, do not use it as
part of normal startup or event-to-event updates.

If an existing event form is missing its mandatory pronoun selector, participant-type selector, the default Junior or
organizer page visibility rules, or configuration modules, an explicit additive repair is available. Review the
embedded event defaults (especially age and ticket rules, capacities and prices) and the existing form. An authorized
operator can select **Restore missing settings** under Signup → Settings, or use the one-shot command:

```sh
docker compose -f docker-compose.coolify.yml run --rm --no-deps api --repair-signup-form
```

This repairs only missing core controls/rules on the existing practical, junior and organizer pages and adds absent
configuration modules. Existing explicit fields/rules, settings, page order, and other content remain unchanged;
changed pages receive a new revision. Repeat execution is a no-op. It does not open signup, configure ticket types,
send messages, or create participants. Ticket selections still require matching offered ticket types for the
convention dates and participant age groups. To check staging, use an authorized account to open and save a
representative page, and verify that public signup remains closed.

## Checks

Run the same checks as CI from the Dev Container:

```sh
dotnet restore Fastasys.slnx
dotnet tool restore
dotnet format Fastasys.slnx --verify-no-changes --no-restore
dotnet build Fastasys.slnx --configuration Release --no-restore
dotnet tool run dotnet-ef migrations has-pending-model-changes --context FastasysDbContext --project backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj --startup-project backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj --configuration Release --no-build
dotnet tool run dotnet-ef migrations has-pending-model-changes --context AnnualCalendarDbContext --project backend/src/Fastasys.Modules.AnnualCalendar/Fastasys.Modules.AnnualCalendar.csproj --startup-project backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj --configuration Release --no-build
dotnet test --project backend/tests/Fastasys.Tests/Fastasys.Tests.csproj --configuration Release --no-build --no-restore
npm run format:check --prefix frontend
npm run lint --prefix frontend
npm run test --prefix frontend
npm run build:prod --prefix frontend
```

## Code coverage

In a pull request, open **Checks → Continuous Integration → Summary**. The Backend and
Frontend test jobs show line and branch coverage separately. Download
`backend-coverage` (Cobertura) or `frontend-coverage` (Cobertura, LCOV, and HTML)
from the workflow run's **Artifacts** section. The frontend summary has one
expandable `app` section with full file paths. To browse folders and individual
source lines, extract the frontend artifact and open `lcov-report/index.html`.
There is no minimum coverage threshold.

For C# in VS Code, use **Run with Coverage** in the Testing view with the
already recommended [C# Dev Kit](https://code.visualstudio.com/docs/csharp/testing#_code-coverage).
Open a source file to see its coverage. No additional editor extension is needed.
To generate the same Cobertura format as CI from the terminal instead:

```sh
dotnet test --project backend/tests/Fastasys.Tests/Fastasys.Tests.csproj \
  --configuration Release --results-directory backend/coverage \
  --coverlet --coverlet-output-format cobertura --coverlet-include '[Fastasys.ApiService]*' \
  --coverlet-exclude-by-file '**/Data/Migrations/*.Designer.cs' \
  --coverlet-exclude-by-file '**/Data/Migrations/*ModelSnapshot.cs'
```

Coverage omits generated EF migration designers and model snapshots. The
migration code and its tests are unchanged.

For the same backend coverage as CI, set `FASTASYS_TEST_POSTGRES` to an isolated
test PostgreSQL server; otherwise PostgreSQL-dependent tests do not run.

For Angular, run `npm run test --prefix frontend` from the repository root, or
choose **Tasks: Run Task → Fastasys: frontend tests with coverage** in VS Code.
Open `frontend/coverage/fastasys/lcov-report/index.html` in a browser to inspect
covered and uncovered lines. The generic Vitest Test Explorer starts Vitest
directly and skips the Angular builder that compiles the app and initializes
TestBed. Use the task or the npm command for frontend tests.

## CI

GitHub Actions runs for pull requests, pushes to `main`, and manual dispatches. Backend and frontend jobs run in parallel on Ubuntu runners, cache NuGet/npm packages, and independently verify formatting, builds, tests, and migration drift. CI tracks the newest GA .NET 10 SDK and newest Node 26 release without crossing either major version. Dependabot opens weekly update pull requests for Actions, NuGet, npm, and Docker base images.
