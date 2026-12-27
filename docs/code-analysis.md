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

## Reusing successful CI test results

Test caching is suite-level, not a per-test affected-code guess. For an exact same-repository pull request cache hit, the workflow may reuse coverage and the successful run identifier without executing the same suite again. It reports the source run explicitly; main pushes, manual dispatches and fork PRs run the full suites. Format, lint, build and migrations still run.

The key hashes the tested component's Git tree and shared repository inputs (other component and documentation-only `docs/`, `README.md`, `AGENTS.md` are excluded), runner image/architecture, SDK/runtime versions and UTC date. Backend also includes freshly resolved NuGet assets and the actual PostgreSQL image ID. Frontend uses the committed package lock. Shared build, dependency or workflow changes deliberately invalidate both suites; documentation-only edits do not. Fixtures and dependencies stay inside the component or shared input roots. A test that reads the other component or documentation must include that source in its input key. A cache entry is written only after a successful job with coverage, and a missing/incomplete result causes a real run. No fallback key, cached dependencies or success marker alone bypasses tests. No secrets or participant records in the result cache.

This uses the official [GitHub Actions cache](https://github.com/actions/cache) and its [scope restrictions](https://docs.github.com/en/actions/reference/workflows-and-actions/dependency-caching), not an additional build framework. [Nx task caching](https://nx.dev/docs/features/cache-task-results) is a useful future option when there is a real project/dependency graph; do not claim individual tests are unaffected without such a graph.
