# Signup confirmation intents and delivery

The original non-sending part of #153 is retained. `SignupConfirmationMail__RecordOutbox` is **off by default** and is only an opt-in to recording. This legacy switch does not enable delivery. The production dispatcher is separately configured below.

When a standard signup is confirmed, the handler can stage one `HeldForReview` row in `signup_confirmation_mail_intents` and commit it together with the participant changes. The row is keyed by the confirmed submission's ID, not its bearer token. A submission cannot be confirmed twice and the outbox primary key also prevents duplicates for that submission. A newly confirmed edit has its own submission, with a different event kind. If the save fails, neither a confirmed signup nor a held email intent remains. A dry-run submit does not record an intent.

The row records only submission ID, template key, language, event kind, UTC time and state. It contains **no destination address, participant data, rendered message, signup code, token, or reset link**. Its FK follows submission retention: removing the participant (including the annual signup reset) or the submission removes this held metadata too. A held intent is not a delivery status.

## Infosys parity and deliberate limits

- [Successful confirmation](https://github.com/Alea-Fastaval/Infosys/blob/b6225c471951bddaf592a8c61fb1bbaea5a446d6/include/controllers/signup_api_controller.php) was the automatic trigger, not reviewing or abandoning the form. Staff resend was a separate action. This slice keeps the trigger and distinguishes standard new and edited submissions.
- [Language and Junior handling](https://github.com/Alea-Fastaval/Infosys/blob/b6225c471951bddaf592a8c61fb1bbaea5a446d6/include/controllers/participant_controller.php) select English if explicitly requested or if the participant's correspondence language is English. The existing `signup-confirmation` catalogue family supplies the Danish and English versions. A missing/invalid address or cancelled participant is not staged. A Junior category or actual selected/retained Junior/reserve ticket is excluded from this standard flow so those recipients do not receive adult wording.
- Junior/reserve messages, secure code recovery and separate payment receipt remain separate work. Actual standard delivery and staff resend are described below. The old PHP path exposed a plaintext participant code; Fastasys does not put a code or stored password material into an email job.

Before any dispatcher is added, decide which recent committed intents are eligible; **never automatically release this held backlog**. Recheck that the participant still exists, is eligible and has an approved current destination for this exact event. Suppress stale jobs if signup or address changed; do not resolve an old event to a replacement address. Render an approved, non-stale template and the minimum necessary summary, with an authorized audience-bound recovery URL only when the secure recovery flow exists. Keep retry and deduplication separate from staff resend.

## Production dispatch (opt-in)

The held historical backlog remains held. New standard signup confirmations can now queue delivery in the same commit, with the original recipient and registered choices encrypted in the Signup owner. The summary records actual tickets, dormitory preferences, meals, wear, activity wishes (not assignments), and volunteer availability; it does not copy passwords, private notes, sensitive free text, or the provider's checkout URL. SMTP is executed by a separate worker; a failed/ambiguous delivery or expired sending lease is held for review, not retried automatically.

After the complete payment stack is integrated, configure the existing `TEMPLATE_MAIL_ENABLED=true` and SMTP credentials/from address, plus runtime variables:

- `SIGNUP_CONFIRMATION_DISPATCH_ENABLED=true` and `SIGNUP_CONFIRMATION_PRODUCTION_APPROVED=true`.
- `SIGNUP_CONFIRMATION_PUBLIC_BASE_URL`: trusted Fastasys public HTTPS origin (no path, e.g. the actual installation's public frontend origin).
- `SIGNUP_CONFIRMATION_REGISTRATION_URL`: actual trusted public registration HTTPS URL.
- `SIGNUP_CONFIRMATION_CONTACT_EMAIL`: real registration contact address.

The worker stays quiet until valid config and the mail transport are available. It rechecks latest confirmed signup and current recipient against the protected original snapshot; changed addresses/superseded signups never get the old message. It renders the existing language-matched signup template and the stable Fastasys payment link while checkout may still be pending. Zero balance is explicit. Never use an incoming Host header or expose raw provider URLs or signup codes in email.

Staff with Signup Management or Send Participant Email privilege may check status and explicitly queue resend from the participant action. An uncertain prior send requires an explicit acknowledgment, and duplicate clicks cannot enqueue multiple messages while queued/sending. Historical held rows without a protected snapshot are not automatically dispatched or silently converted.


## Staff-only test confirmation email

In the authenticated signup designer preview, reviewing remains read-only. For an organizer with signup-form edit access, **Send a test confirmation email** is selected by default; they may uncheck it before confirming the fictional registration. Nothing is sent on review alone. This is separate from the real signup worker and held/queued intents: it re-evaluates the reviewed draft using the staff preview's canonical server validation and price, refuses changed/invalid or Junior previews, and uses the existing standard Danish/English confirmation template and saved overrides, with a mandatory TEST subject and body notice. The recipient is read from the active signed-in staff account; the draft's email and raw personal/free-text fields are never used as message data. The test summary contains only reviewed catalogue choices and synthetic identity. No participant, submission, payment, checkout job or outbox intent is created and there is no provider request.

The immediate test requires configured authenticated STARTTLS template SMTP and a trusted HTTPS Fastasys origin: preferably `TEMPLATE_MAIL_LOGIN_URL` (its origin), otherwise configured `SIGNUP_CONFIRMATION_PUBLIC_BASE_URL`. Existing configured signup contact email is preferred, with the SMTP sender address as fallback. Both the registration and illustrative payment links lead only to the authenticated `/management/signup-preview` page: they contain no bearer capability or real payment link. This explicit test does not enable the participant dispatch flags or release held intents. It exercises recipient selection, the current template override, server-reviewed pricing, and SMTP submission, not the creation of a real invoice or inbox delivery. A 30-second per-staff cooldown and a 15-minute bounded process-local duplicate guard prevent rapid repeated attempts; no automatic retry after uncertain SMTP acceptance. The interface distinguishes relay acceptance, configuration/validation refusal and unknown delivery.
