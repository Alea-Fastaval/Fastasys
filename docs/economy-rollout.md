# Fastasys economy rollout

## Organizer areas and budgets

The catalog reuses existing area IDs and stores annual contacts and notes
separately. The active year follows the central convention start. A HAG
contact or area lead can be a named contact or a linked account; neither
assignment grants access on its own. Removal of unused areas hides them
from the catalog and new selections without deleting the data. The admin
catalog reports the actual budget state; annual wishes and wider directory
visibility are not part of this implementation. No production data was
imported.

See [the budget workflow](budget-workflow.md) for what the draft,
submission, approval and correction flows do. Historical comparisons,
stable series IDs across years, and what-if pricing remain future work.

## Next slices

1. **Ledger and payment entry:** Bilag, grouped reimbursements and private
   attachments. At Deltagere → Betalinger, record manual bank transfers.
   Let entrance volunteers find/create a walk-in, record the actual amount
   and channel, and check in without granting treasury rights. Only
   authorized Alea finance users reconcile cash, card and MobilePay/Vipps
   or correct an erroneous/duplicate payment. Preserve the original and a
   traceable correction. Replace the existing check-in balance adjustment when real payment entry is
   enabled: checking in or undoing check-in must not create or undo a payment.
   Confirm the payment methods permitted at the door before enabling cash.
   Do not expose individual payments as a Finance
   menu item. Distinguish paying, checking in and receiving bank settlement.
2. **Dashboards and import:** Budget versus actual and daily sales.
   Provider-neutral participant matching and duplicate protection. Import
   Nets/Vipps with preview and exception handling. Reconciliation must
   not count a manually registered payment and its imported match twice.
3. **Close and export:** Remaining tasks, reconciliations, a scoped Excel
   export and a reviewer package with a voucher index and permitted
   attachments. Reconcile a completed period against the existing workbook
   before replacing it.
