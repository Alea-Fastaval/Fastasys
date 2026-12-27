# Fastasys implementation patterns

These are the implementation defaults for new and changed features under the [architecture agreement](architecture.md). Examples are illustrative, not templates to copy mechanically. Existing examples may predate the agreement; preserve observable behavior while migrating, and do not copy a legacy shortcut simply because it exists.

## Backend: vertical slices within modules

For a new use case, name the capability and operation first. For example, the future reference slice for the existing Hero Force assignment action could use this structure:

```text
backend/src/Fastasys.ApiService/
  Modules/
    HeroForce/
      AssignParticipant/
        AssignParticipantRequest.cs
        AssignParticipant.cs
      Contracts/
        ...
  Controllers/
    HeroCoordinationController.cs
backend/tests/Fastasys.Tests/
  HeroForce/
    AssignParticipantTests.cs
```

This is an illustrative first step inside the current API project, not a directory already present. Existing controllers keep their HTTP routes and authorization. Where a slice is simple, the request and operation may share a file; create additional files only to clarify distinct responsibilities. As real module projects emerge, keep slice ownership and contracts unchanged.

| When | Required default | Avoid |
| --- | --- | --- |
| Add an HTTP operation | Locate the owning module and slice. Use a typed request/response; enforce policy and scope, validate request shape, and map to HTTP responses at the boundary. For uncomplicated reads/CRUD, use EF Core directly in the slice. | Returning EF entity graphs, one giant controller per application, or imposing a controller/service/repository chain on every operation. |
| Model a business invariant | Use the domain language and keep a rule in the owner. Model a meaningful value object/entity/aggregate when its semantics justify it. Put pure calculations in a domain function or model; use an application operation to coordinate effects. | Copying capacity, eligibility or time rules between endpoints, trapping rules inside persistence fields, or inventing aggregates for trivial CRUD. |
| Call another module | Use a named, narrow contract; inject the appropriate abstraction with built-in DI. If another module owns a write, ask it to perform it through its contract. Keep entities and IQueryable within the owner. | Importing another module's internal controller/service, using shared DbContext to bypass ownership, creating interfaces that only mirror classes, or circular dependencies. |
| Query data | Prefer no-tracking reads and project just the data needed by the response. Apply scope/filtering before loading results. Use the existing pagination conventions for unbounded staff lists. | Loading whole tables or entity graphs for a few fields, or moving data filtering to the client when it enforces access. |
| Write data | Keep a simple write simple. When consistency spans several writes or requests can race, enforce the invariant in the API/database, use a transaction where needed and reuse the relevant lock/order. Use stable conflict codes where the UI must react differently; follow the existing contract when updating endpoints. Leave data unchanged on rejection. | A check-then-write race, ad hoc locks unrelated to other writers, or relying on a UI refresh to protect capacity. |
| Change public contracts, data or logs | Review DTOs and migration effects together when both change. Use configured Fastaval dates, existing time helpers and an injectable clock where the rule depends on now. Follow the domain audit patterns for material changes and keep operational diagnostics separate; do not log secrets or raw personal data. | Synchronized client/server deployment assumptions, database-default surprises, or logs as a substitute for transactional integrity. |

Existing examples of specific behaviors (not completed modular slices): [RunsController](../backend/src/Fastasys.ApiService/Controllers/RunsController.cs) for DTOs, policies, no-tracking projection and room-write conflicts; [ScheduleWriteLock](../backend/src/Fastasys.ApiService/Services/ScheduleWriteLock.cs) for one existing scheduling boundary, not a generic lock for every domain.

Sources: [Bogard's vertical slices](https://www.jimmybogard.com/vertical-slice-architecture/), [Microsoft's domain model guidance](https://learn.microsoft.com/en-us/dotnet/standard/microservices-architecture/microservice-ddd-cqrs-patterns/microservice-domain-model) and [DI guidelines](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection-guidelines).

## Frontend: feature components, local state and explicit requests

Keep a new screen and its private components, services and tests in its feature folder, organized by user-facing concept. For example:

```text
frontend/src/app/features/hero-force/
  coordination/
    hero-coordination.ts
    hero-coordination.html
    hero-coordination.scss
    hero-coordination.spec.ts
    ...
```

This is an illustrative layout based on the existing coordination feature. Add a dedicated feature data service for a new flow, name it by its responsibility, and use the Angular Style Guide for file naming and organization. A feature's private UI and service state are not an import API for other features.

| When | Required default | Avoid |
| --- | --- | --- |
| Add a screen or flow | Keep it in the owning `features/` folder. Use a route/page component to coordinate view state and actions; extract presentational components when useful. Put shared UI in the existing Fastasys UI layer only when it is reusable across features, and start with the [staff page guide](staff-page-guide.md). | Feature-to-feature imports for private code, page-specific copies of common controls, or new abstractions for hypothetical reuse. |
| Manage state | Use signals for mutable local UI state and `computed()` for derived values, e.g. filtered rows or the selected item. Keep writes in named actions and expose read-only state where appropriate. Follow signal inputs, outputs, queries and built-in template control flow. | Duplicating derived values in writable state, using `effect()` to synchronize two signals, or adding a global store for one screen. |
| Read or write through HTTP | Encapsulate typed `HttpClient` requests in the owning feature's injectable data service. Keep the service focused on data access, not all view state. Model loading, failure, empty and save-in-progress states. For repeated searches, let the latest request win; manage subscriptions that outlive the view (e.g. `takeUntilDestroyed`). | New direct HTTP logic scattered over components, untyped transport data in templates, additional wrappers that only forward one call, or treating failed loads as empty results. |
| Build forms | Follow the closest existing form and shared controls. Keep the edit draft separate from persisted data, map it explicitly to the API DTO and present field errors near their fields. Disable repeated saves and preserve user input on failure. Existing template-driven forms remain supported; using signals does not require migrating forms. Choose a new form technology (typed Reactive Forms or Signal Forms) only after confirming shared-control compatibility in an agreed pilot, following [Angular’s form comparison](https://angular.dev/guide/forms/signals/comparison). | Mixing form approaches in one workflow without reason or encoding business rules only in the browser. |
| Handle access and feedback | Use the same privileges for visible actions and the route where practical; the API makes the final access decision. Use existing notification and translated error patterns. | Hardcoding role names where there is already a privilege check, or using a hidden button as enforcement. |

Existing examples of individual behaviors: [Heltestyrken coordination](../frontend/src/app/features/hero-force/coordination/hero-coordination.ts) for local state and derived collections; [activity form](../frontend/src/app/features/activities/activity-form/activity-form.ts) for form state and shared controls; [routes](../frontend/src/app/app.routes.ts) for privilege guards. Direct page-local HTTP calls in legacy code are candidates for migration, not the preferred pattern for new flows.

Sources: Angular's [Style Guide](https://angular.dev/style-guide), [Signals](https://angular.dev/guide/signals), [HTTP guide](https://angular.dev/guide/http/making-requests) and [RxJS interop](https://angular.dev/ecosystem/rxjs-interop/take-until-destroyed).

## How to apply the patterns

- Before editing, locate the owner of the business rule, and identify the use case and its public contract. If two existing patterns disagree, follow this guide for the new change and explain why in the PR; do not rewrite older code just to make it look uniform.
- Example: a room picker uses Angular for selection and feedback, but the API decides whether the room is available. If another planner takes it while the picker is open, the API rejects the write and the picker refreshes without silently choosing another room.
- Test at the boundary that can prove the rule. For this example, the component test proves the choice and feedback; a PostgreSQL-backed test proves conflicting writes cannot both succeed.
- If the change needs an exception, name the concrete problem the default cannot solve, the alternative and its tradeoff. Use an ADR for significant and lasting deviations. See [engineering standards](engineering-standards.md) for the review checklist.
