# Fastasys accounting overview

The read-only **Economy → Accounting overview** requires Admin or an
accounting view/edit privilege. It does not expose participant names,
bank information, transaction identifiers, or payment-provider records.

- **Signup charges** group active participants' current items by source,
  including overnight stays, actual donation tiers, assigned paid
  activities, food, meal support, wear, membership and other tickets.
  Meal support is a negative line, and wear and food respect quantities.
  A signup wish or cancelled schedule does not create an activity charge.
- **Recorded participant payments** sum the participant paid fields,
  including payments still recorded on annulled participants. The field
  already includes check-in settlement; do not add it again.
- **Recorded outlet sales** group by outlet and product and use the
  amounts captured on the sale, not the current catalogue price.

The totals are deliberately not combined. Fastasys does not allocate
receipts to each signup item, and this report is not bank reconciliation.
Payments outside Fastasys, including separately booked sponsorships,
are not represented. Mock payment-provider transactions are excluded.

## Outstanding signup payments

**Participants → Outstanding payments** follows Infosys' debtor list:
the current signup price less the full registered amount paid. Only
active participants with a positive difference are shown. It is not the
check-in settlement (which uses assigned places), does not use a historical
quote or mock payment transactions, and does not send reminders.
