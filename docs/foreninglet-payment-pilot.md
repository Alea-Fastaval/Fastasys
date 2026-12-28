# ForeningLet hosted payment pilot

This is an isolated, staff-only payment integration while the GoMember API is being clarified (#239). It is **off by default** and does not open participant signup, send payment reminders, book money or issue refunds. The online payment service is separated behind `IHostedPaymentProvider` so another provider can later use the same local payment flow.

## Provider contract

[Official ForeningLet API v1 documentation](https://docs.foreninglet.dk/documentation/danish/api.html) describes HTTPS Basic authentication, creating members and invoices, the one-time card payment window and recorded payments/refunds by posting-date interval.

By default the pilot creates a synthetic debtor using `POST /api/member?version=1` with a synthetic label and the configured activity ID. It creates a single invoice with the local Fastasys transaction reference in its description, the debtor's internal ID and the outstanding signup amount in DKK units (`POST /api/invoice?version=1`). The invoice response must identify the invoice, echo its description and exact amount and provide an HTTPS checkout link on the documented ForeningLet host/path. No participant name or contact details are sent by default. For the isolated test account only, `OnlinePaymentPilot__UseParticipantContact=true` opts into the validated first name, last name, email and mobile fields of the explicitly selected test participant. Never enable this for real attendee data without the approved production privacy/payment configuration. Dietary information, participant credentials, card data and unrelated profile fields are never sent.

The database reserves a pending attempt before communicating with the provider; the debtor and invoice IDs are stored separately from the local reference. Repeat requests can retrieve the existing unpaid invoice via `GET /api/invoice/id/{id}?version=1` if its amount remains valid and payment history shows no matching entries. Ambiguous writes are not retried. The stored account reference prevents accidentally reusing an existing invoice when an operator changes account configuration. One outstanding attempt is allowed per participant for the pilot.

The active-Admin status endpoint reads `GET /api/payments/startdate/{from}/enddate/{to}?version=1` within the documented 31-date maximum. One matching recorded payment of the exact amount, same debtor and invoice is reported as evidence; mismatched, partial, duplicated, refunded or ambiguous entries need review. The documentation does not establish a per-entry currency, transaction ID, signed webhook, settlement or fees contract. It is not safe to post automatically from this evidence. The local status stays Pending and `Participant.AmountPaid` is never changed. Returning from the hosted page cannot mark a registration paid.

## Isolated test setup

1. Create a separate [test association](https://web.foreninglet.dk/kom-i-gang), including its own test activity and test card payment setup. Confirm with ForeningLet that it is isolated from live acquiring and can create/pay invoices using test credentials only. Do not copy production credentials or enable real payments.
2. In that account, obtain API credentials from **Konto → Opsætning → Integrationer → API**; its documented `GET /api/ping?version=1` can verify connectivity. Keep credentials in the deployment secret store or local user secrets. Do not commit credentials, log them, share them in chat or expose them to the browser. Use a unique non-secret account reference tied to this association. Do not repoint the same test database to a different association.
3. Use a separate Fastasys test database, create one synthetic participant and assign a ticket with an outstanding whole-DKK signup balance. Do not use a real participant or modify actual accounts.
4. Configure the API only in that isolated environment, and run migrations. For example, set these configuration keys via secrets or environment variables (`__` separates sections):
   - `OnlinePaymentPilot__Enabled=true`
   - `OnlinePaymentPilot__IsolatedTestAccountConfirmed=true`
   - `OnlinePaymentPilot__TestParticipantId`: the synthetic participant's database ID.
   - Optional `OnlinePaymentPilot__UseParticipantContact=true`: use only synthetic contact details in the confirmed isolated account.
   - `OnlinePaymentPilot__ActiveProvider=ForeningLet`: unsupported providers fail closed.
   - `OnlinePaymentPilot__ForeningLet__AccountReference`: a unique non-secret label for the isolated association.
   - `OnlinePaymentPilot__ForeningLet__ActivityId`: the internal test activity ID.
   - `OnlinePaymentPilot__ForeningLet__ApiUsername` and `OnlinePaymentPilot__ForeningLet__ApiPassword`: privately supplied API credentials.

If any mandatory configuration is missing, the endpoint fails closed. The API refuses this pilot in the Production host environment even if the configuration is set to enabled. Keep `Enabled` false outside this pilot. No production config is changed by the implementation.

## Docker and Coolify configuration

For the application using `docker-compose.coolify.yml`, add these runtime environment variables in Coolify's application **Environment Variables** settings. Store the username and password as secrets, not build-time variables. Do not place values in source control, build arguments, frontend variables, command output or logs.

| Coolify variable | API configuration key | Default |
| --- | --- | --- |
| `FORENINGLET_API_USERNAME` | `OnlinePaymentPilot__ForeningLet__ApiUsername` | empty |
| `FORENINGLET_API_PASSWORD` | `OnlinePaymentPilot__ForeningLet__ApiPassword` | empty |
| `FORENINGLET_ACCOUNT_REFERENCE` | `OnlinePaymentPilot__ForeningLet__AccountReference` | empty |
| `FORENINGLET_ACTIVITY_ID` | `OnlinePaymentPilot__ForeningLet__ActivityId` | `0` |

All four variables are optional and passed only to the API service at runtime; neither frontend, database, migrations, nor image build receives them through Compose. Supplying them alone does not activate payments. Coolify remains configured for Production, where the application refuses the pilot; no pilot-enabling variable is forwarded by the production Compose file. Do not change the production host environment or remove the guard to try a payment.

For a separate local Compose test installation, copy `.env.example` to `.env` and add only the confirmed isolated test credentials and reference/activity. Local Compose also maps `ONLINE_PAYMENT_PILOT_ENABLED`, `ONLINE_PAYMENT_PILOT_ISOLATED_TEST_ACCOUNT_CONFIRMED` and `ONLINE_PAYMENT_PILOT_TEST_PARTICIPANT_ID` to the corresponding pilot options. Leave them at their disabled/zero defaults except when following the isolated test steps above. Recreate the API container for configuration changes. Do not print a fully resolved Compose configuration containing real credentials.

## Exercise the pilot

- In the existing API reference, authenticate as an active Admin (a revoked Admin role invalidates pilot access even with an older token) and call `POST /api/payments/create` with `{"participantId": <synthetic id>}`. The server calculates the amount from the current registration, less the canonical recorded balance. It returns a Pending attempt, local transaction ID and checkout URL. Open the URL only in the confirmed test environment and use the provider's approved test payment mechanism. Do not share the checkout link.
- Query `GET /api/payments/{transactionId}/status` as Admin before and after the test. The status shows the local attempt and separate provider evidence, not a financial posting. An unsigned callback or browser redirect has no effect.
- Repeating the create call must not create another member or invoice. After an uncertain response, verify in the provider's test association using the local reference; do not clear a pending row or retry provider writes while the earlier invoice may be payable.
- Test cancellation, an unavailable provider, and an exact test payment. Verify the provider's amount, invoice reference, currency semantics and debtor. Reconcile a test refund/fee/payout with the same invoice and confirm the provider's durable transaction IDs and settlement semantics with ForeningLet and finance.

Before production opening: confirm account/currency and provider status semantics, implement independently verified idempotent financial posting against the canonical balance with finance's approval, cover concurrent signup edits/manual payments, refunds and reconciliation, add participant authentication and the public payment link/return UX. The existing public signup is deliberately closed and remains unchanged. This pilot does not close #152 or #239. Local and CI tests use a controlled HTTP handler; they do not prove external payment support or production readiness.


### Durable checkout preparation

The owner reserves one hosted attempt across provider and account before performing external writes. It commits explicit member/invoice preparation stages before sending each non-idempotent POST; an interrupted or ambiguous POST requires review and cannot silently create another member or invoice. A previously verified debtor in the same provider account may be reused; contact updates deliberately omit activity IDs to avoid replacing membership assignments. Known invoice IDs survive missing checkout URLs and are looked up rather than replaced. A validated URL is stored using ASP.NET Core Data Protection, with a verification timestamp, and is not included in host projections or logs. If a link is stale or no longer available, the provider's recorded evidence governs review; the row is never automatically cancelled or superseded. The pending lookup also refuses legacy pending attempts in other providers. No payment is posted based on checkout creation or a browser redirect.

Deployment must preserve Data Protection keys for durable bearer capability and protected URLs. Production activation and provider cancellation/settlement semantics remain separate release gates.

### Participant link key persistence and provider/account selection

Compose mounts an API-only persistent Data Protection key directory. Back up these keys securely alongside the database, restrict access to the API's identity, and use a separate key volume for each installation (including staging). Replacing existing ephemeral container keys causes old transient previews to expire; the new persistent ring is required before issuing hosted links. Do not copy staging keys to production. The hosted link purpose is separate from seven-day development-preview tokens; a capability is tied to the latest confirmed signup and current participant password version, not a provider URL. Its default 365-day lifetime is bounded, and expired/revoked links need authenticated reissue by the signup or staff flow. Provider switching does not invalidate a still-valid capability.

For controlled setup, find the actual activity with the read-only `GET /api/activities?version=1` endpoint before using its ID. Use `include_past_settlement=true` only when inspecting historical events. The activity ID is passed at member creation, not the invoice POST; confirm the accounting destination in controlled acceptance. The account reference is a stable non-secret label per provider account, independent of the festival year; never reuse it with credentials for a different account.

### Production participant checkout

The original staff-only pilot remains disabled in production. The separate participant checkout worker is production-capable but fail-closed by default. After integrating the complete implementation and reviewing the account/data-processing configuration, set the API runtime variables in Coolify:

- `FORENINGLET_API_USERNAME`, `FORENINGLET_API_PASSWORD`, `FORENINGLET_ACCOUNT_REFERENCE`, `FORENINGLET_ACTIVITY_ID` for the intended live account and festival activity.
- `PARTICIPANT_CHECKOUT_ENABLED=true` and `PARTICIPANT_CHECKOUT_PRODUCTION_APPROVED=true` (explicit release gate; never set on a staging installation with live credentials).
- `PARTICIPANT_CHECKOUT_ACTIVE_PROVIDER=ForeningLet`. Unimplemented providers fail closed.

Registration confirmation queues checkout preparation within the same PostgreSQL transaction, then returns without waiting for any external request. The worker claims a durable lease, reads the current confirmed signup and canonical outstanding balance, calls the provider using only relevant contact fields, and rechecks the signup and amount before exposing a verified URL. The public endpoints authorize the Fastasys capability and poll this local state, not the provider. A changed signup/balance, an ambiguous external write or a still-pending old provider attempt is held for review. A provider URL is not settlement evidence. This change does not itself enable production, dispatch email or post payments.
