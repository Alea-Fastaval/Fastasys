# Signup module (#334)

Signup owns the configured form, opening dates, a participant's review token, validation, price evaluation, confirmation and prefill. Public signup retains its existing availability gates; this migration does not enable public registration, mail delivery, payments or a new provider.

## Vertical slices and transaction

- `Forms` and `Settings` own stored definitions, the editor, JSON/display validation and revision-checked Copenhagen opening dates. `Submissions` retains staff-only listing and deletion of unconfirmed reviews. The Admin-only reset endpoint delegates the existing destructive edition cleanup to an explicit cross-owner composition workflow; the existing confirmation checkbox, cascade behavior and one save are unchanged.
- `Review/ReviewSignup` handles price-only quote and submission using the same evaluator. Evaluation of a review uses an untracked participant snapshot. Quote access is the existing short-lived capability; it never exposes signup values or a review token.
- `Confirmation/ConfirmSignup` owns the transaction: lock the submission row first, verify the token/identity, then acquire the Activities schedule locks in sorted order before loading and evaluating current facts. Both previously reviewed total and recorded paid amount must match. Token consumption, saved participant, all owner-staged changes and optional held mail intent commit together. Invalid, stale or already-confirmed requests do not create an additional participant or consume a fresh review incorrectly.
- `Load/LoadSignup` is read/prefill after participant credential verification. Participants owns credential verification, lockout persistence and confirmed metadata; Signup owns the address-rate guard and existing quote capability. No authorization policy or rate limit was changed.

## Contracts

Tickets, Food and Wear retain their published option/price and staged replacement contracts. Activities supplies the public offered activities/runs, private evaluation facts and the existing per-schedule lock operation; its pure overlap/wish rules and public enum values are published without changing storage or JSON. It alone stages reviewed wishes, preserving hidden/cancelled wishes and unrelated rows. Hero Force alone stages reviewed general availability, preserving staff categories. Participants stages confirmation metadata after the evaluated profile snapshot is persisted. Existing matching food/wear row identities, issued status and ticket IDs remain intact. Historical price and paid amount are compared; no payment is attempted.

Transitional seam: the legacy evaluator applies form fields to a shared `Participant` snapshot rather than a separate domain model. `ReadProjections/Signup/SignupPrefill` loads the existing joined snapshot; `Workflows/Signup/SignupParticipantSnapshot` distinguishes tracked confirmation from untracked review/load and retains lowest-free participant ID insertion. `Workflows/Signup/SignupConfirmation` composes provider-owned staged writes in the caller's existing transaction; the shared EF entity model and joined prefill/settings lookups remain intentionally transitional. A separate physical assembly extraction and payment/communications migration must complete these seams; no claim of separate storage or independently committed modules.

## Frontend and verification

The existing participant signup client remains typed. Administrative pages/config/submissions/settings/reset now belong to the same Angular signup feature and call a typed administration client. Existing staff routes, preview guards, whole-form validation and signal state are unchanged. Other features use the public signup API; the ESLint owner check protects private imports.

Existing real PostgreSQL duplicate-confirm/held-outbox and failed-outbox rollback regressions are retained, together with the closed-signup, changed-total/paid and edit-history suites. A focused PostgreSQL test holds the actual schedule cancellation lock and verifies that a public confirmation waits, then refuses the cancelled wish and writes neither participant nor confirmed token. No real mail or payment is sent in tests.
