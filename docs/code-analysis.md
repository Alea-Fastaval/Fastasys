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
