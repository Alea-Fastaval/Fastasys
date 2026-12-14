# Fastasys economy: festival budgets

This is the first functional economy increment, delivered together with organizer areas (#228).
It follows screen 1 (Budgetforløb) of the Fastasys Økonomi Stitch project, using
Fastasys's navigation, theme and components. Mock roles and example data from the
design are not available in the application.

- **Økonomi → Budget**: annual summary, shared posts, area detail, proposal
  revisions and approval. Only named posts with budget lines appear in the report.
  Shared posts like Indgang have their own rows, with Finance/HAG as owner.
  Areas without budget lines can start a proposal via the separate scope
  picker. Approved and proposed figures stay distinct, including zero amounts
  and proposed removals. Line labels group the display within a scope/year;
  they do not define cross-year identities. The existing reporting and participant balance functions
  stay available. Disabled economy menu items are gone; the old accounting
  bookmark redirects to **Økonomi → Regnskabsoversigt**.
- Assign an active user as an area lead for the relevant year and grant their
  role `budget_area_edit` to edit and submit that area's budget. Assigning a lead
  alone does not grant budget access. Accounting readers can inspect all scopes
  but cannot approve. Grant `budget_approve` only to HAG delegates. System
  administrators retain access. The API checks live grants and area assignments.
- Submitted snapshots, approvals, returns and corrections are immutable events.
  An amendment does not replace the approved version until approval. A direct HAG
  correction must include a reason. Removing a draft line does not delete it
  from any earlier submitted or approved version. A version stamp protects
  against replacing newer edits. There are no writes to the participant,
  payment or sales tables.
- The budget has no payout action. Booked expenses from [receipts and claims](receipt-workflow.md) are shown separately. Advances,
  manual payments on participant profiles, Alea reconciliation, historical
  series/scenarios, year close and exports remain future work; the current
  income, expense and net columns are approved budget figures. No Google Sheet data were
  imported, and the catalog displays the real current-year workflow state. Do not remove the remaining read-only
  reports until comparable figures are available in the new accounting module.

The active year comes from the convention start date in the central signup
settings. It is not a browser/calendar year or a page-level selector. The
admin page rejects stale-year writes. For unused areas only, deleting from the
catalog removes the area from new selections without destroying the row.
Budgets in any year, existing participants, contacts and notes block removal.
