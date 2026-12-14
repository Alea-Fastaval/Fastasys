# Participant bank payment records

The participant card has a **Payments** panel for Alea finance, distinct from
the finance overview and check-in. Assign `finance_participant_payment_manage`
to the authorized finance role alongside its existing participant access.
The API verifies the live privilege and active account for reads and writes.
The migration creates the privilege without granting it automatically.

A new record includes the already received amount, booking date, a bank
reference, optional bank fee and note. The credited amount must be in whole
DKK because the existing participant balance is in whole DKK. A decimal
bank fee is tracked separately and is not added to or deducted from
`AmountPaid`. Reference matching ignores leading/trailing whitespace and
letter case; one active record can use a reference per festival year.
The active convention supplies the festival year independently of the bank date.

Posting and reversing update the same `AmountPaid` used in participant balances
and existing finance reports. Do not book the same money twice (including money
already accounted for at check-in or in legacy amounts). Check-in undo only
subtracts the stored check-in settlement; it does not undo a bank record.
Reversal stores the actor, time and a mandatory reason. It preserves the
original and permits re-registering the reference on the correct participant.
Only the active festival year can be changed. Audited balances cannot be
overwritten through the standard participant edit endpoints, and audited
participants can be annulled but not deleted.

This does not move money or register refunds, and it does not reconcile a
bank statement or import provider records. It does not infer a budget post
for the whole transfer: a transfer can cover several charge types.
