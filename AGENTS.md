# Working in Fastasys

Start with [Architecture](docs/architecture.md) to choose which feature and layer own the change. Read [Engineering standards](docs/engineering-standards.md) before changing code or tests. Use [Implementation patterns](docs/implementation-patterns.md) to choose a frontend or backend pattern, and link or explain significant departures in the PR. Start with the existing feature and describe the observable behavior the change should preserve or fix. Read the [domain guide](docs/fastaval-domain.md) for product terms and the [staff page guide](docs/staff-page-guide.md) for UI changes.

- Follow repository lint and formatting configuration. Prefer a focused diff and reuse existing components, services and helpers before adding new abstractions.
- Test the behavior at the boundary that owns it. UI visibility is not server authorization, and EF InMemory is not PostgreSQL. Prefer a regression that fails for the original bug over coverage-only tests.
- Run the relevant [repository checks](README.md#checks). Report what ran, what did not, and any migration or rollout implications.
- Treat proposed [code analysis](docs/code-analysis.md) separately from required checks. Do not enable billing, AI scans or new merge gates as part of an unrelated change.
