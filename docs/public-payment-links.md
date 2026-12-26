# Participant payment link infrastructure (preview only)

This is the participant-facing companion to the ForeningLet staff pilot. Public signup remains closed; neither preview route creates invoices, sends mail, nor records a payment. Do not enable production payments until the provider's checkout and verified reconciliation have been proven end to end.

## Check the experience

- Run the existing explicit frontend `signup-preview` build on localhost and visit `/internal/payment-preview`. The amount is a fictional DKK 350 and Pay online is disabled. Normal production builds do not include this route. `/payment` is the actual public landing page and safely shows unavailable when there is no valid link.
- In the existing staff **Email templates → Signup confirmation** preview (Danish or English), the conditional `paymentDetails` example contains a deliberately invalid `https://fastaval.example.invalid/payment#token=EXAMPLE_ONLY` link. The preview is plain text and cannot send email.
- To test actual read-only linking with a fictional confirmed standard registration, run the API in **Development** against an isolated database, with `PublicPaymentLinks__EnableDevelopmentPreview=true`. The confirmation response includes a relative `paymentLink` if a balance is outstanding; the signup confirmation UI links to it. This switch is ignored in production. No online payment can start even when it is on. Junior and reserve-list tickets do not receive these adult confirmation links.

## Contract and activation gates

The link is `/payment#token=<protected capability>`. It carries no participant ID, signup code, amount, gateway secret, or checkout URL as a plaintext URL parameter. The browser removes the fragment from its address bar and keeps it in memory only. API calls send it in JSON, never query parameters. Opening the link again after refreshing restores access. Neither server nor browser should log the capability. Links expire after seven days; a password reset, later confirmed signup, annulment, check-in or deletion of the submission invalidates the link. The protection purpose is separate from signup quote/confirmation tokens.

| Request | Current outcome |
|---|---|
| `POST /api/public/payments/preview` with `{token}` | Generic unavailable unless the explicitly enabled development capability matches the latest confirmed signup and owner. In that case the server returns the canonical current signup price minus the amount-paid ledger (zero minimum); `canPay` is still false. |
| `POST /api/public/payments/start` with `{token}` | Always 503 unavailable; no provider call or checkout URL. |

Both requests use the public signup CORS and rate-limit configuration and send no-store responses. The UI understands the future ready, unavailable, pending, review-required and settled statuses; for checkout it accepts only a verified HTTPS ForeningLet card-payment-window URL. Before enabling it, require a server-side provider allowlist, current balance and participant revalidation under the durable attempt lock, protection-key persistence/rotation, reviewed expiry policy, unknown-response recovery, and idempotent creation. The browser's return path is not a payment confirmation.

Mail delivery is a separate future activation. The existing held confirmation outbox records no recipient, token, body or signup code and is not dispatchable. When implementing the actual mail dispatcher, populate the existing conditional `paymentDetails` placeholder using the same payment-link issuer, with the approved HTTPS public frontend origin from configuration (never a request Host header), only when the provider is enabled and there is a payable balance. Otherwise show unavailable without a link. Do not insert the fictional example URL into a delivered message. A gateway URL must never go directly into the confirmation email.

See issue #152 (registration, payments and reconciliation) and issue #239 (future GoMember provider). This preview neither authorizes production rollout nor changes the existing provider configuration.
