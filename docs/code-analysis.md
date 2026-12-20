# Code analysis: proposed rollout

Keep static analysis separate from test evidence. A code scanner can flag a suspicious pattern; it cannot tell whether Fastaval assigns the right people to a room or whether a test would catch the wrong assignment.

| Option | Role in Fastasys | Cost and setup |
| --- | --- | --- |
| GitHub Code Quality | Maintainability and reliability findings in GitHub; recommended first pilot | [GitHub's billing docs](https://docs.github.com/en/billing/concepts/product-billing/github-code-quality) explicitly allow public organization repositories without a paid plan. AI findings and assignment to Copilot have separate billing checks. Use standard GitHub-hosted runners and check the enablement screen before saving. |
| GitHub code scanning with CodeQL | Security-oriented analysis; a separate feature even though Code Quality uses the CodeQL engine | [Available for public repositories](https://docs.github.com/en/code-security/concepts/code-scanning/code-scanning). Consider separately; do not count security scans as a test-quality or maintainability gate. |
| SonarQube Cloud OSS | Alternative if GitHub's reports are missing a useful view or language coverage | [Sonar's OSS plan](https://docs.sonarsource.com/sonarqube-cloud/administering-sonarcloud/managing-subscription/subscription-plans) documents branch and PR analysis for public projects. Verify eligibility and authorize the GitHub App separately before connecting. Do not self-host or run both tools by default. |

## Phase 1: baseline, then observe

1. Review the [engineering standards](engineering-standards.md) first. Leave current lint, tests and coverage unchanged.
2. After agreement on the standards, a maintainer can open [Fastasys repository settings](https://github.com/Alea-Fastaval/Fastasys/settings), then **Security → Code quality**. Follow [GitHub's enablement guide](https://docs.github.com/en/code-security/how-tos/maintain-quality-code/enable-code-quality). Confirm the repo-only scope, standard hosted runners and zero paid commitment. Check which of C# and JavaScript/TypeScript the settings offer and verify both in the scan results; do not assume coverage imports or language analysis work until seen.
3. Keep AI scanning, paid features, automated remediation and merge rules off. Let the default-branch scan establish a baseline and inspect a few representative frontend and backend PRs. Record useful findings, false positives and PR turnaround, rather than equating a long findings list with success.
4. Continue only if maintainers find the signal useful. If a stricter rule is later justified, propose it separately and target actionable new findings, not legacy backlog or an arbitrary line-coverage target. Leave the existing ReportGenerator reports in place. If the pilot is noisy, disable it rather than running a second scanner in parallel.

No tooling, billing, repository settings, or CI change is part of this proposal.
