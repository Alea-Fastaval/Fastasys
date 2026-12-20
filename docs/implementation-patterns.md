# Fastasys implementation patterns

These are proposed defaults for new and changed code. They build on the patterns Fastasys already uses; examples illustrate individual choices, not a requirement to copy an entire file. Start with [architecture](architecture.md) for dependency directions and feature ownership. See [engineering standards](engineering-standards.md) for verification and [the domain guide](fastaval-domain.md) for Fastaval terminology.

## Frontend: feature components, local state and explicit requests

| When | Default | Avoid |
| --- | --- | --- |
| Adding a screen or flow | Keep it in the owning `features/` folder. Use a route/page component to coordinate loading, UI state and actions. Put shared UI in the existing Fastasys UI layer only when it is reusable across features, and start with the [staff page guide](staff-page-guide.md). | Feature-to-feature imports for shared business rules, page-specific copies of common controls, or new abstractions for hypothetical reuse. |
| Managing state | Use signals for mutable local UI state and `computed()` for derived values, e.g. filtered rows or the selected item. Keep writes in named actions. Follow existing signal inputs, outputs, queries and built-in template control flow. | Duplicating derived values in writable state, using `effect()` to synchronize two signals, or adding a global store for one screen. |
| Reading or writing through HTTP | Use typed `HttpClient` requests. Keep simple page-local calls local; use a feature service when multiple consumers need the same endpoint, request mapping or cancellation behavior. Model loading, failure, empty and save-in-progress states. For repeated searches, let the latest request win; manage subscriptions that outlive the view. | Unnecessary wrappers around every call, leaking untyped transport data into templates, or treating a failed load as an empty result. |
| Building forms | Follow the closest existing form and shared controls. Keep the edit draft separate from persisted data, map it explicitly to the API DTO and present field errors near their fields. Disable repeated saves and preserve user input on failure. Start a new form technology with an agreed pilot, not a rewrite. | Mixing form approaches in one workflow without reason or encoding business rules only in the browser. |
| Handling access and feedback | Use the same privileges for visible actions and the route where practical; the API makes the final access decision. Use the existing notification and translated error patterns. | Hardcoding role names where there is already a privilege check, or using a hidden button as enforcement. |

Examples: [Heltestyrken coordination](../frontend/src/app/features/hero-force/coordination/hero-coordination.ts) for local state, derived collections and typed requests; [activity form](../frontend/src/app/features/activities/activity-form/activity-form.ts) for form state and shared controls; [routes](../frontend/src/app/app.routes.ts) for privilege guards.

## Backend: API boundary, domain rules and EF Core

| When | Default | Avoid |
| --- | --- | --- |
| Adding an endpoint | Follow the owning ASP.NET Core controller and existing HTTP contract. Use typed request/response DTOs. Enforce access policy and scope on the server, validate the request, and keep auth/HTTP response details at the boundary. Simple CRUD can use the existing DbContext directly. | Returning EF entities as API contracts, requiring a new service and repository for every entity, or trusting client visibility checks. |
| Implementing business rules | Keep uncomplicated rules near their feature; extract pure calculations when they can stand alone, or a feature service when a rule or workflow must be reused across entry points. Choose the simplest existing boundary that keeps one source of truth. | Copying authorization, capacity, eligibility or time rules between screens and endpoints, or introducing CQRS/MediatR or a new architecture layer without a concrete reason and team agreement. |
| Querying data | Prefer no-tracking reads and project just the data needed by the response. Apply scope/filtering before loading results. Use the existing pagination conventions for unbounded staff lists. | Loading whole tables or entity graphs for a few fields, or moving data filtering to the client when it enforces access. |
| Writing data | Keep a simple write simple. When consistency spans several writes or requests can race, enforce the invariant in the API/database, use a transaction where needed and reuse the relevant lock/order. Use stable conflict codes where the UI must react differently; follow the existing contract when updating endpoints. Leave data unchanged on rejection. | A check-then-write race, ad hoc locks unrelated to other writers, or relying on a UI refresh to protect capacity. |
| Changing public contracts, data or logs | Review DTOs and migration effects together when both change. Use configured Fastaval dates, existing time helpers and an injectable clock where the rule depends on now. Follow the domain audit patterns for material changes and keep operational diagnostics separate; do not log secrets or raw personal data. | Synchronized client/server deployment assumptions, database-default surprises, or logs as a substitute for transactional integrity. |

Examples: [RunsController](../backend/src/Fastasys.ApiService/Controllers/RunsController.cs) for DTOs, policies, no-tracking projection and room-write conflicts; [ScheduleWriteLock](../backend/src/Fastasys.ApiService/Services/ScheduleWriteLock.cs) for one existing scheduling boundary, not a generic lock for every domain.

## How to apply the patterns

- Before editing, locate the nearest supported example and the code that owns the rule. If two existing patterns disagree, follow this guide for the new change and explain why in the PR; do not rewrite older code just to make it look uniform.
- Example: a room picker uses Angular for selection and feedback, but the API decides whether the room is available. If another planner takes it while the picker is open, the API rejects the write and the picker refreshes without silently choosing another room.
- Test at the boundary that can prove the rule. For this example, the component test proves the choice and feedback; a PostgreSQL-backed test proves conflicting writes cannot both succeed.
- If the change needs an exception, name the concrete problem the default cannot solve, the alternative and its tradeoff. Update this guide only when the team agrees the decision should apply more widely.
