# Fastasys engineering standards

This is a proposed baseline for contributors and automated coding assistants. The **already enforced** section describes the repository today. The rest describes how we propose to make new changes; it is not an instruction to rewrite working code. For product language and UI conventions, see the [Fastaval domain guide](fastaval-domain.md) and [staff page guide](staff-page-guide.md).

## Already enforced

- **Frontend:** [Angular ESLint](../frontend/eslint.config.mjs) favors signal inputs and queries, read-only signal properties, `output()`, `inject()`, and built-in template control flow. Feature code uses Fastasys shared UI instead of importing NG ZORRO directly. Prettier handles formatting. The translation check compares Danish and English keys and checks statically identifiable references; dynamic key families must be explicitly accounted for.
- **Backend:** [.editorconfig](../.editorconfig) and [Directory.Build.props](../Directory.Build.props) define .NET formatting and SDK analyzer settings. EF Core migrations live with the API. CI checks for model changes without a migration.
- **Verification:** [CI](../.github/workflows/ci.yml) runs format, build, tests and migration checks as appropriate. Frontend specs use Vitest through Angular's test builder; backend tests use xUnit and include real PostgreSQL in CI. Coverage is published for both; there is no percentage gate. See the [README](../README.md#checks) for commands and report locations.

## Implementation patterns

Use the [implementation patterns](implementation-patterns.md) to choose where UI state, forms, HTTP requests, domain rules and database writes belong. Follow the nearest supported example before introducing a new pattern.

## Design and change scope

1. **Start with the behavior and its owner.** Write down who can do what, what must stay true after the operation, and what must not change. Use Fastaval's terms and preserve existing behavior unless changing it is part of the task. For replacements, compare old and new workflows, including failure states.
2. **Follow the existing feature boundary first.** Use Angular feature components for interface and workflow state, shared components for genuinely shared UI, and API services for HTTP. Keep the API contract explicit with typed DTOs. Keep reusable domain rules in named functions or services when it avoids conflicting implementations. Do not introduce a new application layer, repository wrapper over EF, or state framework just to fit a pattern.
3. **Keep authority on the server.** Hide unavailable actions in Angular, but enforce rights, event/area scope and data integrity in the API. Read and write may have different rights. Take care that alternate entry points apply the same rule. Critical multi-record changes should commit together; a rejected operation must not leave partial writes or misleading audit entries.
4. **Preserve contracts and data.** For API, schema or event-date changes, consider existing records, consumers and the previous deployed version. Document intentional incompatibilities and rollout order. Where relevant, verify both fresh schema and upgrade with existing rows. Use configured Fastaval dates and the existing Copenhagen time helpers, not the browser date or a fixed UTC offset.
5. **Keep the review focused.** Prefer a small change that completes the behavior to a wide cleanup. Fix directly related debt if leaving it would duplicate a rule or hide a defect; separate unrelated formatting and refactors. Record lasting tradeoffs next to the affected feature or in this guide when they apply project-wide.

## Tests that earn trust

Choose the cheapest test that can actually fail for the risk you care about. Add another layer only if it catches a different failure.

| Risk | Where to test | What to assert |
| --- | --- | --- |
| A calculation, classification or boundary rule changes | Pure unit test in xUnit or Vitest | Explicit input/output examples, a boundary and a meaningful rejection; no copies of the production algorithm to compute expectations |
| A user cannot complete an Angular flow | Component test via Angular TestBed and Vitest | Operate the rendered UI. Assert visible results, actions and the outgoing request when it matters. Stub the HTTP boundary, not the rule or component under test |
| An API returns the wrong result or exposes an action to the wrong role | HTTP integration test through the ASP.NET Core test host | Exercise routing, authorization and serialization; check the response and persisted effect where relevant. A direct controller test alone does not run middleware or authorization filters |
| A query, migration, transaction, lock or constraint behaves incorrectly | Integration test against isolated PostgreSQL with the existing [test database helper](../backend/tests/Fastasys.Tests/PostgresTestDatabase.cs) | Assert the stored result or rollback. For concurrency, use separate connections and coordinate the operations instead of sleeping. EF InMemory is not evidence that PostgreSQL behaves correctly |
| A key journey breaks across UI and API | A small browser check with test data | Verify from the entry point people use, including applicable rights and an important error path. For UI changes check keyboard use, responsive layout and both languages where relevant |

- **Regression before reassurance.** For a bug, show that the test fails with the original behavior and passes with the fix, when feasible. For a new high-risk rule, temporarily reverse or remove that rule locally and check that the relevant test fails for the expected reason. Revert the temporary change; do not commit it. The PR should state what you actually verified, not just how many tests ran.
- **Assert outcomes independently.** Use explicit expected values tied to requirements. Avoid reusing the production method to derive the expected result, asserting only a mock call or success status when data integrity matters, or snapshotting an entire page when only one action matters.
- **Name the case and own its data.** Use synthetic fixtures scoped to the test or subject. Control the clock for time-sensitive behavior, isolate state, and avoid test order, shared mutable fixtures, and sleeps. Show whether zero, missing, and no-op mean different things. Do not turn a flaky test green by silently weakening its assertion.
- **Measure relevant coverage, not total coverage.** Read changed branches as a prompt to ask what can fail. A small negative test that catches the wrong authorization or a partial save is better than many tests that only execute lines. Keep local and CI entry points aligned and measure test speed before changing isolation or removing checks.

### Fastasys examples

- **Team room selection:** a component test verifies the chosen room is sent, not just that a dropdown opens. A backend overlap test checks the second play block, confirms the gap remains free, and verifies no team is created on rejection. These tests protect separate failure modes.
- **Overnight assignment history:** verify that a real change creates an audit record for the exact participant and night; repeating the same change or submitting one the API rejects must not. Scope the assertion to that subject, rather than counting all rows in a shared log.

## Before requesting review

- State the changed behavior and what stays compatible. For server writes, cover success and the meaningful denial, invalid input or conflict; assert unchanged data on rejection where that is part of the contract.
- Run the relevant checks from the [README](../README.md#checks). If PostgreSQL-dependent tests did not run, say so. For changed UI, check the actual page and include screenshots when useful or requested.
- If the change affects rights, check an allowed and a denied role. If it affects data shape, review the migration and its rollout. If it changes user-facing text, update both languages. Note gaps explicitly.
- Keep the documentation current when a PR changes a standard. Use [the code analysis proposal](code-analysis.md) before adding a scanner or merge gate.
