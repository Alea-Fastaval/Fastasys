# Fastasys economy rollout

## Organizer area foundation

The first slice reuses existing organizer area IDs (including the IDs used by
participant and activity logic). Global metadata belongs to the area; named
responsibilities, notes and the interim budget submission flag belong to its
festival year. Selected accounts use existing Fastasys user IDs, without
granting roles or depending on Keycloak. An organizer area may be archived in
this catalog without removing participant history. Legacy participant pickers
are unchanged.

Each festival year supports multiple HA contacts and area leads. This is an
admin-only catalog; broader contact visibility and annual wishes/allocation
are separate follow-ups. No spreadsheet
rows or production data are imported by this change.

## Next slices

1. **Budget:** Optional area owner, or a shared item owned by Økonomi/HAG.
   Area-scoped draft and request editing, HAG-only approval and a fast
   correction workflow that preserves prior approved snapshots. Give items
   stable cross-year identifiers. Keep historical comparisons and what-if
   quantities and prices separate from live checkout. Replace the interim
   submission flag with the status of the actual linked budget request.
2. **Ledger and payment entry:** Bilag, grouped reimbursements and private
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
3. **Dashboards and import:** Budget versus actual and daily sales.
   Provider-neutral participant matching and duplicate protection. Import
   Nets/Vipps with preview and exception handling. Reconciliation must
   not count a manually registered payment and its imported match twice.
4. **Close and export:** Remaining tasks, reconciliations, a scoped Excel
   export and a reviewer package with a voucher index and permitted
   attachments. Reconcile a completed period against the existing workbook
   before replacing it.
