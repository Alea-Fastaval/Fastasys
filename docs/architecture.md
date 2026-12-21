# Fastasys architecture

**Decision proposed for review:** Keep a client–server application with a layered monolithic backend and explicit feature boundaries. Move toward stronger internal boundaries as a feature needs them. Do not start a system-wide restructuring.

## What exists today

- The Angular SPA is organized by feature and talks to one ASP.NET Core API over HTTP. The frontend and API are separate runtime components; the API is a single application, not a collection of independently deployed domain services.
- The API contains HTTP controllers, services and EF Core persistence in the same project and uses PostgreSQL. There are logical layers, but their boundaries are not all enforced by separate projects. Simple endpoints already use the DbContext directly.
- Feature areas such as activities, room usage, participants, finance and Heltestyrken are useful ownership boundaries, not independent deployables. Do not call them isolated modules where they still share persistence and implementation details.

## Rules for new or changed code

| Boundary | Default when in doubt |
| --- | --- |
| UI → API | A frontend feature owns its pages and view state. It calls a typed API contract; it does not enforce authoritative permissions or business invariants. Shared UI provides reusable controls, not another feature’s business logic. Route guards and hidden actions are UX, not substitutes for API checks. |
| HTTP → use case | The controller owns authentication/authorization integration, request validation, DTO mapping and HTTP responses. Simple CRUD and read projections may use EF directly. Extract a named feature service when a workflow coordinates multiple writes, owns a nontrivial invariant, or needs to serve multiple callers. It owns the write and transaction boundary when needed. |
| Business rule → framework | Keep pure decisions and calculations independent of Angular, HTTP and EF. Pass the facts they need in and return a result that a caller can apply. A use-case service may use EF directly; do not add repository interfaces merely to wrap DbContext. |
| Feature → feature | Choose one owner for each rule and write path. Other features ask through a named service, reusable domain query or read projection rather than editing the owner’s tables independently or copying its rules. Reports may read across domains using explicit projections; a report does not own those records. |
| Persistence → presentation | Keep entities and persistence concerns on the backend. Expose purpose-built DTOs, not EF entity graphs. Keep migrations explicit and preserve deployed consumers and existing data unless the PR documents an intentional change. |

**Example:** Heltestyrken owns assignment of a hero shift. It can read actual team time blocks from Activities to detect a conflict, rather than redefining what counts as an assigned game. A participant programme or printed participant sheet can show both kinds of assignment in a read projection without creating game seats to represent hero shifts. No separate service deployment is needed for either use case.

## Adoption and review

- Apply the rules to the feature being changed. For a cross-feature write, a new dependency direction or an exception, note the owner, the invariant and how the change is tested in the PR. Prefer tests of observable authorization, persistence and rollback to tests that merely assert layer names.
- Use the existing lint rules and review checklist first. Consider automated boundary checks only once a boundary is explicit and the rule can distinguish established legacy code from new dependencies.
- Keep the system together until an observed need justifies a split, such as a genuinely independent release lifecycle or workload. Don't introduce microservices, new projects, a mediator or a generic repository only to fit an architectural label.

See [implementation patterns](implementation-patterns.md) for examples and [engineering standards](engineering-standards.md) for test selection.
