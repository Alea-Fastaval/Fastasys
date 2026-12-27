# Code analysis and architecture enforcement

Static analysis is one source of evidence, not proof of good architecture or correct business behavior. Use the existing [.NET SDK analyzers](https://learn.microsoft.com/en-us/dotnet/fundamentals/productivity/code-analysis), [Angular/TypeScript ESLint](../frontend/eslint.config.mjs), compiler checks and test suite first. Do not introduce a separate analysis project, scanner or custom CI script unless a particular rule and its verification justify the extra maintenance.

## Existing checks and incremental adoption

- Backend formatting, compiler/SDK analyzers, build, tests and EF migration checks run in the existing CI. Frontend formatting, Angular/TypeScript lint, tests and build run there too. Backend and frontend coverage reports inform reviews; there is no percentage threshold.
- [PR #311](https://github.com/Alea-Fastaval/Fastasys/pull/311) proposes a transitional module rule in the existing xUnit suite with Microsoft's stable Roslyn APIs. It does not enforce the complete architecture, and is separate from this documentation change.
- Prefer C# project references and access modifiers for real backend module boundaries. For frontend imports, extend the existing ESLint configuration using standard [no-restricted-imports](https://eslint.org/docs/latest/rules/no-restricted-imports) rules where suitable. Verify with both allowed and deliberately forbidden examples, including aliased and relative imports.
- Baseline existing debt explicitly when a new rule is introduced. Block new violations, not the entire legacy backlog; verify that resolving an exemption lets us remove it, and that changing an exemption does not silently bypass the rule. Avoid duplicating one check in multiple jobs. Measure CI impact before requiring additional checks.
- Review remains necessary for domain meaning, vertical-slice cohesion, dependency direction, authorization and test quality. See [architecture](architecture.md) for the ordered implementation steps and [engineering standards](engineering-standards.md) for evidence required.

## Additional scanners: free/open-source project only

| Option | Role in Fastasys | Cost and setup |
| --- | --- | --- |
| GitHub code scanning with CodeQL | Security-oriented analysis; a maintainer has reported enabling default setup. Verify its actual results separately from code-quality or architecture rules. | [Available for public repositories](https://docs.github.com/en/code-security/concepts/code-scanning/code-scanning). Do not count security scans as test-quality evidence. |
| GitHub Code Quality | Optional future maintainability/reliability pilot, distinct from CodeQL security scanning. | [GitHub's billing docs](https://docs.github.com/en/billing/concepts/product-billing/github-code-quality) describe public repository eligibility and separate costs for AI features. The enablement screen must confirm zero incremental cost; do not activate any paid product or AI option. |
| SonarQube Cloud OSS | Alternative if existing checks and GitHub results leave concrete gaps in maintainability analysis. | [Sonar's OSS plan](https://docs.sonarsource.com/sonarqube-cloud/administering-sonarcloud/managing-subscription/subscription-plans) documents branch and PR analysis for public projects. Verify eligibility and authorize the GitHub App separately before connecting. Do not self-host or run both tools by default. |

If a maintainer later approves a free quality-scanner pilot, establish a default-branch baseline, inspect representative frontend/backend PRs and record actionable findings, false positives and turnaround before considering a blocking gate. Avoid AI scans and auto-remediation; do not enable billing. Target new actionable findings, not legacy backlog or an arbitrary line-coverage target.

No tool installation, billing, repository settings, or CI change is part of this agreement's documentation PR.

## Reusing successful CI checks

GitHub Actions retains all eight required jobs. Each check (backend format, build, tests and migrations; frontend format, lint, tests and build) may reuse an exact successful result on a same-repository pull request. The job summary links to the original successful run and explicitly states that no new check executed. Main pushes, manual dispatches and fork PRs always execute every check. A miss or incomplete entry executes the normal command; coverage reports and artifacts are still generated and uploaded for each test job. Verification-only builds have no downstream artifact consumers, so a reusable build result need not store compiled binaries.

Each result key includes the check name, its component's Git tree, shared root inputs (excluding the other component and documentation-only `docs/`, `README.md`, `AGENTS.md`), runner image and architecture, actual SDK/runtime versions and UTC date. The backend restores NuGet before fingerprinting resolved assets; its test key includes the actual PostgreSQL image ID and its migration key includes the installed EF tool files. The frontend key includes the package lock as part of its tree. Changes to shared build, dependency or workflow inputs invalidate both components. Documentation-only changes do not. If a check depends on the other component or documentation, extend its input key before relying on reuse. There is no result fallback key, no unverified output, and no secret or participant data in the result cache.

Dependency and intermediate caches serve a different purpose: official [setup-node npm caching](https://github.com/actions/setup-node#caching-global-packages-data), [NuGet packages](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-restore) and [Angular's persistent compiler cache](https://angular.dev/cli/cache) speed up actual work on a result miss. Angular's intermediate cache is restricted to the same runner, toolchain, package lock and build/test target; the Angular builder validates its own cache entries and still runs normally. Partial intermediate-cache restoration is never proof a check passed. Never cache `node_modules`, arbitrary .NET `bin/obj` trees or database state.

Use the official [GitHub Actions cache](https://github.com/actions/cache) and its [scope restrictions](https://docs.github.com/en/actions/reference/workflows-and-actions/dependency-caching): a PR-created cache belongs to its merge ref, so sibling stacked PRs do not automatically share entries. A successful default-branch run can seed eligible exact results; keys refresh daily or when the runner/tools change. [Nx task caching](https://nx.dev/docs/features/cache-task-results) is a useful future option when there is a real project/dependency graph; do not claim individual tests are unaffected without such a graph.

### Measured CI baseline

The first [all-check cache run](https://github.com/Alea-Fastaval/Fastasys/actions/runs/52097545295) executed all eight checks, saved all eight successful results and published both coverage artifacts. Its elapsed time from first runner log to last job log was 2 minutes 50 seconds (excluding initial queue time and final status publication). Angular intermediate archives were about 1.2 MB for Build and 2.0 MB for Test. Compare actual warm PR runs against this baseline; cache reuse does not make changed-code test execution inherently faster.
