# Fastasys economy: scope review for PR #228

| Workflow | Works in the PR | Still needed before it replaces the old process |
| --- | --- | --- |
| Organizer areas | Single table and editor, central event year, HAG contacts, leads, area email, notes, budget status and guarded removal. | 2027 data import, individual contact details and directory; annual wishes/assignment and project/files are separate follow-ups. |
| Budget | Named posts, priority/notes, drafts, submission, review and audited approvals/corrections. The prior approved version remains while a change is proposed. Only the centrally active year is writable. | Historical data import and stable identities across renamed years. |
| Alternatives | Budget contains temporary side-by-side columns based only on the previous festival's approved budget. Direct quantity, price and total discount inputs; no database or live price writes. | Nothing to configure for discounts. Prior-year approved data must exist to use the tool. |
| Actuals and history | Approved budget vs posted Fastasys expenses; manually recorded bank payments are separate. Compare known years and choose corresponding posts even after renamed entries. | Full booked income and actual net, daily target-vs-actual and reconciled channel totals, historical data backfill. Legacy operational figures are not audited receipts. |
| Receipts and expense claims | Private attachment, split allocation, posting, single reimbursement registration and documented reversal before reimbursement. Refunding a claim does not count the cost again. | Advances, grouped payouts, correction after reimbursement, volunteer submission and any additional receipt fields agreed before migration. |
| Participant payments | For authorized Alea finance, record or reverse manual bank transfers on the participant card. History, duplicate-reference protection and canonical balance. | Walk-in payment capture at the door, provider import/API, reconciliation of cash/card/MobilePay, and retirement of legacy check-in adjustments. |
| Year close and export | Not in the PR. | Follow-up list, year-close workflow, XLSX/CSV and reviewer bundle with authorized documents. Validate a completed workbook year before retiring Sheets. |

QA uses synthetic data. Do not merge this as a drop-in replacement for the
existing finance workflow or import existing financial records without agreed
mappings and reconciled totals.

## Test budget access with FastaQuest

Assign the new roles to three separate, non-admin test users. The migration
creates unassigned role presets and never modifies a role with the same name.

1. In **Admin → Arrangørområder**, edit FastaQuests for the active year.
   Link the user with **FastaQuest Områdeansvarlig** as an area lead and the
   user with **FastaQuest Arrangør** under **Arrangører**.
2. The organizer sees the area's draft, submitted proposal and approved budget
   in **Økonomi → Budget**, without edit or approval actions. The area lead can
   also edit and submit. Both roles require an assignment for the selected year;
   the role name alone does not grant access to any area.
3. **HAG** adds cross-area budget access, approval and the finance overview.
   It does not grant Admin, Alea receipt management or participant-payment
   recording and reversal. HAG contact assignments do not grant the HAG role.
