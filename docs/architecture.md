# Fastasys architecture

**Decision:** Adopt a modular monolith with Vertical Slice Architecture, Domain-Driven Design (DDD), Dependency Inversion (DIP), and a feature-oriented Angular frontend following the official Angular Style Guide.

**Status:** Agreement for new and changed code when this document is merged. Existing code is a migration baseline, not evidence that these principles are already implemented everywhere.

## Context and rationale

Fastasys is a client–server application: an Angular SPA communicates with one ASP.NET Core API backed by PostgreSQL. Today, controllers, services and EF Core persistence share an API project. We want clearer ownership, dependencies and tests without turning one system into multiple independently deployed services or rewriting working code.

The selected principles complement one another. Modularity determines **who owns** a capability, DDD determines **how we understand and model** it, vertical slices determine **how use-case code is organized**, and DIP determines **which direction dependencies point**. Angular has its own framework-specific conventions. These are engineering decisions for Fastasys, not a claim that one universal architecture specification requires all of them.

## 1. Modular Monolith: system and module boundaries

- Keep one deployable backend and the existing PostgreSQL database. A module is a cohesive business capability, not a database table, controller, or separately deployed service.
- A module owns its business rules and writes. Other modules use a narrow published contract or a deliberately designed read projection, not the owning module's implementation, EF entities, or arbitrary writes to its tables.
- During migration, new module-owned backend code belongs under `Fastasys.ApiService.Modules.<Module>`. Cross-module access is through the providing module's `Contracts` namespace. The existing shared DbContext is transitional and does not confer ownership of all its tables.
- Gradually extract cohesive modules into ordinary .NET projects. Mark implementation types `internal`; expose only contracts and the module's registration/composition surface. The API remains the composition root. Do not reference another module's implementation project from a business use case; if necessary, use a small separate contract assembly to avoid cycles. Do not create layers/projects mechanically for every small feature.
- No new cyclic module dependencies, cross-module entity navigation as a public contract, or unreviewed cross-module writes. Cross-module transactions may still be necessary for consistency inside this monolith; document the owners, transaction/locking boundary and rollback behavior rather than introducing eventual consistency merely to imitate microservices.

**References:** Kamil Grzybek's [Modular Monolith with DDD](https://github.com/kgrzybek/modular-monolith-with-ddd) is a concrete C# reference implementation; we adopt its encapsulation objective, not every event bus, persistence or project-layout choice. Microsoft's [C# internal access modifier](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/internal) and [.NET architectural principles](https://learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/architectural-principles) explain the native compiler and dependency mechanisms.

## 2. Vertical Slice Architecture: organization inside a module

- Structure new use cases around the operation a person performs, e.g. assign a hero shift, rather than adding unrelated operations to a global controller/service/repository hierarchy.
- Keep the use case's request/response, validation, application logic and relevant tests close together. Keep HTTP-specific concerns at the HTTP boundary; do not move authorization or transactional behavior just to move files.
- Simple reads and CRUD can project directly from EF Core. Complex workflows have an explicit application operation that coordinates domain rules, persistence, the transaction and its result. Extract shared domain rules only when they have real shared meaning.
- A slice is a cohesive change boundary, not a requirement for a mediator, command-handler class, repository layer, or one file per concept. Separate read and write behavior where useful; full CQRS, separate read/write databases, event sourcing and MediatR are not mandated.

**Reference:** Jimmy Bogard's original [Vertical Slice Architecture](https://www.jimmybogard.com/vertical-slice-architecture/) article and [Contoso University sample](https://github.com/jbogard/contosoUniversitydotnetcore) show how use-case coupling replaces rigid horizontal layers. The sample is useful for structure, not a dependency/version template.

## 3. Domain-Driven Design: model the actual festival

- Use the language shared by Fastaval organizers, participants and developers (the [domain guide](fastaval-domain.md)). Identify bounded contexts according to meaning and responsibility with the relevant organizing teams. Do not assume one table, permission group or menu entry equals a bounded context.
- Use entities for concepts with identity, value objects for concepts defined by their values, and aggregates where a real consistency boundary is needed. Keep invariants with their owning model or domain service; prevent invalid state instead of relying on a UI check.
- Keep domain decisions independent of ASP.NET Core, EF Core, Angular and external providers. Pass in facts and an explicit clock where needed. Application operations coordinate effects; infrastructure implements storage and integration. Do not invent rich domain objects or repositories for simple CRUD merely to claim DDD compliance.
- Model uncertainty explicitly: an unknown historical value is not zero; a signup wish is not an assigned game seat. A contract exposes the facts needed by its consumers without revealing a different context's entire model.

**References:** Eric Evans's [DDD Reference](https://www.domainlanguage.com/ddd/reference/) defines the strategic and tactical patterns. Microsoft's [domain model guidance](https://learn.microsoft.com/en-us/dotnet/standard/microservices-architecture/microservice-ddd-cqrs-patterns/microservice-domain-model) and [implementation in C#](https://learn.microsoft.com/en-us/dotnet/standard/microservices-architecture/microservice-ddd-cqrs-patterns/net-core-microservice-domain-model) provide practical examples; their microservice deployment context is not our deployment architecture.

## 4. Dependency Inversion and SOLID

- High-level policy must not depend on a lower-level implementation detail. At a real boundary, use a small abstraction shaped by the operation and its consumers, implemented by the provider. The composition root supplies implementations using the built-in .NET DI container.
- Keep pure domain code free of infrastructure dependencies. An application slice may use EF Core directly when that is the simpler appropriate implementation; keep the dependency out of the domain rule itself. Do not wrap every DbSet in a generic repository or create an interface for every class.
- Apply SOLID deliberately: single responsibility (cohesive behavior), open/closed (use stable extension points when needed), Liskov substitution (honor contracts), interface segregation (small relevant surfaces), and dependency inversion (depend on policies/abstractions in the correct direction). Use KISS and YAGNI to avoid speculative infrastructure.

**References:** Robert C. Martin's [Dependency Inversion Principle](https://www.cs.utexas.edu/~downing/papers/DIP-1996.pdf) and [Principles and Patterns](https://objectmentor.com/resources/articles/Principles_and_Patterns.pdf); Microsoft's [.NET architecture principles](https://learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/architectural-principles) and [dependency injection guidelines](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection-guidelines); Martin Fowler's [YAGNI](https://martinfowler.com/bliki/Yagni.html).

## 5. Angular frontend

- Organize by feature area under `frontend/src/app/features/`, keeping screens, their local components, services and tests together. `shared/` provides intentionally reusable UI and infrastructure, never depends on feature internals, and must not become a dumping ground for domain rules.
- Follow Angular's official naming, file organization, standalone components, dependency injection, template, signals and component interaction conventions. Use signal inputs and queries, `output()`, `signal()`, `computed()`, built-in template control flow and typed APIs. Prefer explicit actions and one-way data flow: data down, events up. Use RxJS for asynchronous streams/cancellation and signals for view state; do not mirror derived state with effects.
- Encapsulate feature data access in injectable services for new flows. A feature must not import another feature's private components or state. Cross-feature use goes through an explicit public feature API, reusable shared infrastructure or composition at the route/shell. Avoid a global store unless a shared state problem justifies it.
- API authorization, eligibility and consistency remain authoritative. Client validation is for responsiveness; it cannot replace server validation. Reuse shared controls and follow the [staff page guide](staff-page-guide.md).

**References:** Angular team's [Style Guide](https://angular.dev/style-guide), [Signals](https://angular.dev/guide/signals), [HTTP requests](https://angular.dev/guide/http/making-requests), and [component inputs](https://angular.dev/guide/components/inputs) / [outputs](https://angular.dev/guide/components/outputs). See [implementation patterns](implementation-patterns.md) for worked examples in our structure.

## Ownership example: Activities, Hero Force and participant programme

Activities owns game seats and their actual play blocks. Hero Force owns allocated shifts. The participant programme displays both, but does not own either. Both write paths use the same server-side scheduling-conflict policy; neither may overwrite the other's assignment. An assignment or reschedule that overlaps a game or hero shift must be rejected with all relevant blockers, preserving existing records. Include the 15-minute hero arrival window and every activity play block when testing this policy. Signup wishes alone do not constitute an assigned game. See [the domain guide](fastaval-domain.md) and [Hero Force coordination](hero-force-coordination.md).

This describes the agreed design, not proof that every scheduling path already enforces it. The shared conflict rule and its bidirectional integration tests are separate implementation work in [issue #306](https://github.com/Alea-Fastaval/Fastasys/issues/306). The initial module-boundary check in [PR #311](https://github.com/Alea-Fastaval/Fastasys/pull/311) is a transitional check for Activities and Hero Force only.

## Applying and enforcing the decision

New features and newly introduced dependencies must follow this agreement. For an existing feature, preserve its behavior and migrate incrementally within the scope of the change. Do not introduce a new violation because older code already contains one. Any necessary exception must state the reason, narrow scope, owner and intended removal in the PR; existing exemptions cannot be expanded just to pass CI.

| Principle | Current enforcement | Next enforcement / review |
| --- | --- | --- |
| Modular Monolith | Current API is one assembly. #311 proposes a check of two pilot namespaces and an exact legacy baseline. | Extract module projects progressively; use the compiler's access modifiers and project references. Review data ownership and transaction behavior. |
| Vertical slices | No project-wide automated check. | Implement a real slice as the reference; review feature ownership and scope. No arbitrary file-count rule. |
| DDD and DIP | Some domain rules already have named owners; no global enforcement. | Review model and dependency direction; use unit tests for invariants, explicit contracts and compiler-enforced project boundaries. |
| Angular Style Guide / Signals | Angular ESLint, TypeScript strictness and template checks enforce selected rules. | Retain them. Extend existing ESLint import restrictions to block new cross-feature internal imports. Review signal ownership and UX behavior. |
| Test quality | Tests, formatting, build, migrations and coverage reports in CI. | Verify regressions and critical outcomes; review tests for meaningful evidence. No arbitrary coverage percentage gate. |

### The next three implementation steps (separate PRs)

1. **Reference vertical slice:** use the existing Hero Force participant assignment operation as the first bounded use case. Keep its API and existing behavior compatible, move use-case logic to an owner-specific slice, use the relevant domain rule/contract, and demonstrate success and rejection with meaningful data-state tests. Any intentionally new behavior is a separate decision.
2. **Physical backend boundaries:** extract a coherent module or contract boundary in a small step with existing build/test/deployment paths intact. Demonstrate that an attempted internal cross-project reference fails compilation; remove migrated legacy mappings only when their corresponding dependency is gone.
3. **Frontend feature boundaries:** extend the existing [ESLint configuration](../frontend/eslint.config.mjs) using established [import restrictions](https://eslint.org/docs/latest/rules/no-restricted-imports). Inventory existing violations first, enforce the new rule for the pilot, verify allowed and prohibited relative and aliased imports, and do not silently broaden the shared layer.

Each step must be independently reviewable and pass the existing CI checks. This document does not implement those steps. The [engineering standards](engineering-standards.md) define review evidence and the [code analysis policy](code-analysis.md) distinguishes actual checks from proposals.

### Architecture decision records

This document records the foundational decision and its consequences. Record future significant changes (e.g. a different module boundary, a new architectural dependency, a state framework, or a new analysis gate) in a short ADR in `docs/adr/` with title, date, status, context, decision, alternatives, consequences and verification/adoption plan. Link the ADR from the relevant PR; mark superseded decisions rather than erasing their history. Do not create an ADR for routine code edits. Reference: Michael Nygard's [Documenting Architecture Decisions](https://cognitect.com/blog/2011/11/15/documenting-architecture-decisions).
