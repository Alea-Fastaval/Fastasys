# Fastasys economy: receipts and expense claims

**Økonomi → Bilag og udlæg** is available to active accounts with
`finance_receipt_manage` and system administrators. The API rechecks live
access before returning records, amounts, allocation targets, or attachments.
A budget-only privilege does not give access to individual receipts.

1. Create a draft for the active convention year. Enter the receipt date,
   description, purchaser or claimant, amount in DKK and an optional note.
   Mark it as a personal expense if it will need reimbursement.
2. Upload one PDF, JPEG or PNG of at most 5 MiB. Downloads require access,
   use an attachment response, and are not publicly cacheable. Attachment
   content is not rendered as part of the application.
3. Split an expense across approved expense lines. Drafts may be incomplete
   temporarily, but posting requires an attachment and an exact allocation.
   The allocation keeps the approved budget version and the labels at the
   time of posting. Refresh and save again if the budget changed.
4. Posting freezes the draft and counts the split amounts in **Budget →
   Bogførte udgifter**. Record a reimbursement **after** it is paid; recording
   it does not transfer money or count the expense twice. An unreimbursed
   posting may be reversed with a reason; the original stays visible and is
   excluded from booked spending. A reimbursed posting cannot be reversed
   until the reimbursement correction flow is implemented.

The budget column includes only costs recorded through this module. It is
not a complete financial statement: no historical receipts were imported.
The booking-time label is retained for previously posted costs even if the
budget is corrected; cross-year comparisons and stable post identities are
separate work. Direct submissions by volunteers, groups of receipts paid
together, cash issued before purchase, bank details, year-close exports and
bank reconciliation are not included. Do not treat this as a payment system
or a replacement for Alea's full accounting workflow.
