# Fastaval finance module (#337)

- `Finance/Budgets` owns budget proposals, approvals, corrections, version stamps and immutable revision snapshots. Pure domain rules validate lines, calculate totals and determine allowed state transitions. The existing active-year, scoped privilege and concurrency gates still surround one SaveChanges.
- `Finance/Receipts` owns draft allocations, private attachments, posting, voids and reimbursement records. Allocation amounts, approved line identity/version, retained allocation rows, attachment limits/signatures, private download and existing financial rights all remain unchanged. The shared budget snapshot loader no longer depends on a controller.
- `Finance/Reporting` combines provider-owned ticket, food, wear, activity, area and participant ledger facts. Its reports retain the existing grouped prices, distinction between paid/charged/recorded outlet amounts, receipt allocation history and repeatable-read snapshots. Outlet sales use the outlet owner’s published accounting contract after #338.
- `IFinanceAreaBudgetFacts` supplies history/deletion dependencies to organizer-area administration via its neutral adapter. No module acquires another owner's write API. The shared EF schema remains transitional; participant payment history stays in Payments.
- Angular existing economics, budget/scenario, receipts and accounting views share the finance feature and typed HTTP service. Existing navigation, labels and privileges are unchanged.

Evidence: existing real PostgreSQL budget version/access, receipt posting/void/reimbursement, economy history and accounting tests; the existing receipt test additionally proves corrected approval versions reject a stale allocation before posting, then accept an explicitly refreshed allocation.
