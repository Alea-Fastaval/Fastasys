# Activities and Hero Force module boundary pilot

Fastasys is moving toward a modular monolith, not splitting the API or database. See the [architecture agreement](architecture.md). The long-term boundary mechanism is ordinary .NET project references, explicit public contracts and [C# `internal` implementation types](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/internal). Until modules are extracted, the existing xUnit suite uses the actual API project's Roslyn semantic compilation. No custom compiler analyzer, separate CI stage, or runtime dependency is needed for the boundary check.

## First implemented slices

Activities owns game seats and play periods; Hero Force owns allocated shifts. The existing Hero Force assignment route delegates to the [assignment slice](../backend/src/Fastasys.ApiService/Modules/HeroForce/AssignParticipant/AssignParticipant.cs). Its dependency on Activities is an explicit [busy-period contract](../backend/src/Fastasys.ApiService/Modules/Activities/Contracts/IActivityBusyPeriods.cs), implemented by Activities with the same scoped DbContext and transaction. The provider reuses the existing seat/designer/automatic-spot query, but does not expose its EF entities or private types. The controller retains authorization, route and HTTP outcomes. The two former forbidden dependency pairs have been removed from the baseline.

This is a behavior-preserving reference slice, not a redesign of the scheduling rules. It deliberately retains primary-only activity conflict checks and existing capacity, duplicate assignment and rejection ordering. Issue [#306](https://github.com/Alea-Fastaval/Fastasys/issues/306) owns the change to shared bidirectional conflict rules, all play blocks and the arrival window. Remaining legacy controllers and EF models stay in the API assembly for gradual migration, rather than moving files mechanically.

## Automated checks

- The existing backend test checks every new namespace `Fastasys.ApiService.Modules.<Owner>` and the explicitly mapped legacy Activities/Hero Force types. Cross-module dependencies must target the supplying module's `Contracts` namespace; contract types cannot expose module internals. Domain/contract namespaces cannot directly depend on the checked infrastructure/framework namespaces. Module references must be acyclic.
- The existing ESLint `no-restricted-imports` rule blocks static private imports between the Activities frontend (including runs) and Hero Force, and imports into either from shared UI. A deliberate `public-api` entry is the cross-feature boundary; shared UI cannot depend on feature code. Direct NG Zorro restrictions remain intact. Extend the pilot as each next feature is migrated rather than bypass existing legacy code using broad ignores.
- The behavior tests demonstrate assignment success, failure without storage changes, duplicate-at-capacity, primary activity/legacy designer conflicts and the existing last-place concurrency check using PostgreSQL.

These are scoped source-level checks, not proof of full architecture compliance. They do not prove data ownership, indirect dependencies through unclassified legacy types, runtime reflection or dynamic imports. Domain modeling, use-case cohesion, and proper dependency inversion require meaningful code review. Do not modify the baseline to make new violations pass; remove obsolete mappings only when their original types have moved.

Run the existing Backend - Test and Frontend - Lint checks locally:

```sh
dotnet test --project backend/tests/Fastasys.Tests/Fastasys.Tests.csproj --filter-class '*ModuleDependencyTests'
cd frontend && npm run lint
```

As we extract modules into their own projects, retire the transitional mappings and enforce access through ordinary C# project references and access modifiers.

## Hero Force owner completion

The coordination overview, coordinated category/shift creation and assignment/unassignment, legacy category/shift list/create, and participant availability editor now live in HeroForce. Legacy and coordination HTTP policies/DTOs remain distinct; the existing overview uses joined read-only participant name facts (no contact details, no per-participant lookups). Availability validation and ordering are pure rules; the participant programme reads the published Hero availability contract rather than invoking a controller. The existence-only check for the editor deliberately includes annulled participants, while the staffing assignment still requires an active participant. The Hero Force pages and editor own their typed Angular API, and participant programme boxes retain their composed read-only view.

This is a behavior-preserving completion of the reference migration, not implementation of #306. In particular existing assignment checks use primary exclusive activity periods, not all extra blocks or the proposed fifteen-minute arrival rule, and the legacy create-shift validation and participant programme's existing unported HeroTasks projection are unchanged. Shared EF data models and joined read projections remain transitional; actual lock/transaction behavior of the existing assign operation is unchanged.

## Activities completion: catalogue and occurrence lifecycle

The catalogue and karma settings/calculation, artwork, occurrence listing/create/update/cancel/restore/delete and shared schedule-timing/locking code are now in the Activities owner. The catalogue and occurrence slices share the original controller identity for routes, authorization, auditing and access-preview behavior. Pure capacity, room overlap, signup/assignment karma and busy-period calculations accept data values rather than EF models. Karma's existing defaults remain a single set of constants. The schedule deletion guard consumes a narrow neutral read projection of the Voting-owned ballot FK, keeping the existing conflict reason/precedence and RESTRICT constraint without a cyclic Activities/Voting dependency. Shared EF remains transitional.

The Angular catalogue, karma settings and occurrence operations now use a feature-owned typed API and room picker uses the Room owner's booking API. The remaining Runs/seat/wish/pool and their participant editors are the next child migration. This does not change #306 semantics or the existing reschedule/restore locking and transactional behavior.

## Activities completion: teams, seats, wishes and programme

Run/team creation, administration and seat placement, participant seat and wish editors, and the signup pool now live in Activities. The participant programme consumes the Activities-owned contract for assigned/design/automatic spots and wishes; pricing and busy-period readers use the same spot calculation with typed identity rather than constructing Participant entities. The pool and placement slices use bounded participant read projections, preserving the existing participant locks, privacy and joined read efficiency. The Angular run pages and participant seat/wish editors use feature-owned typed APIs; participant detail consumes the public feature entry.

Existing manual versus picker eligibility, priority/role rules, partial success and capacity checks, promotion, cancellation and lock/transaction ordering are unchanged. This does not implement #306, introduce a payment or notification flow, or physically isolate the shared EF schema. Joined reporting queries remain deliberate read projections.
