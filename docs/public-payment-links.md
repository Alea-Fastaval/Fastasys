# Participant payment link infrastructure (preview only)

This is the participant-facing companion to the ForeningLet staff pilot. Public signup remains closed; neither preview route creates invoices, sends mail, nor records a payment. Do not enable production payments until the provider's checkout and verified reconciliation have been proven end to end.

## Check the experience

- Run the existing explicit frontend `signup-preview` build on localhost and visit `/internal/payment-preview`. The amount is a fictional DKK 350 and Pay online is disabled in this design-only preview. Normal production builds do not include this route. `/payment` is the actual public landing page and safely shows unavailable when there is no valid link.
- In the existing staff **Email templates → Signup confirmation** preview (Danish or English), the conditional `paymentDetails` example contains a deliberately invalid `https://fastaval.example.invalid/payment#token=EXAMPLE_ONLY` link. The preview is plain text and cannot send email.
- To test actual read-only linking with a fictional confirmed standard registration, run the API in **Development** against an isolated database, with `PublicPaymentLinks__EnableDevelopmentPreview=true`. The confirmation response includes a relative `paymentLink` if a balance is outstanding; the signup confirmation UI links to it. This switch is ignored in production. No online payment can start with this switch alone; the additional local simulation switches below enable only a simulated checkout. Junior and reserve-list tickets do not receive these adult confirmation links.

## Contract and activation gates

The link is `/payment#token=<protected capability>`. It carries no participant ID, signup code, amount, gateway secret, or checkout URL as a plaintext URL parameter. The browser removes the fragment from its address bar and keeps it in memory only. API calls send it in JSON, never query parameters. Opening the link again after refreshing restores access. Neither server nor browser should log the capability. Links expire after seven days; a password reset, later confirmed signup, annulment, check-in or deletion of the submission invalidates the link. The protection purpose is separate from signup quote/confirmation tokens.

| Request | Current outcome |
|---|---|
| `POST /api/public/payments/preview` with `{token}` | Generic unavailable unless the explicitly enabled development capability matches the latest confirmed signup and owner. In that case the server returns the canonical current signup price minus the amount-paid ledger (zero minimum); `canPay` is false unless the separate isolated development simulation is enabled. |
| `POST /api/public/payments/start` with `{token}` | 503 unavailable by default; only the isolated development simulation returns a simulated start and optional test-demo link. No provider API call. |

Both requests use the public signup CORS and rate-limit configuration and send no-store responses. The UI understands the future ready, unavailable, pending, review-required and settled statuses; for checkout it accepts only a verified HTTPS ForeningLet card-payment-window URL. Before enabling it, require a server-side provider allowlist, current balance and participant revalidation under the durable attempt lock, protection-key persistence/rotation, reviewed expiry policy, unknown-response recovery, and idempotent creation. The browser's return path is not a payment confirmation.

Mail delivery is a separate future activation. The existing held confirmation outbox records no recipient, token, body or signup code and is not dispatchable. When implementing the actual mail dispatcher, populate the existing conditional `paymentDetails` placeholder using the same payment-link issuer, with the approved HTTPS public frontend origin from configuration (never a request Host header), only when the provider is enabled and there is a payable balance. Otherwise show unavailable without a link. Do not insert the fictional example URL into a delivered message. A gateway URL must never go directly into the confirmation email.

See issue #152 (registration, payments and reconciliation) and issue #239 (future GoMember provider). This preview neither authorizes production rollout nor changes the existing provider configuration.

## Isolated development simulation (no real checkout or mail)

The full local signup flow can now exercise the confirmation-page and **test email preview** payment link, a simulated checkout, and a simulated receipt. Run the existing `signup-preview` frontend build on localhost (`/internal/signup-preview`) and the backend against an isolated, disposable database with these environment variables:

```sh
ASPNETCORE_ENVIRONMENT=Development
PublicPaymentLinks__EnableDevelopmentPreview=true
PublicPaymentLinks__EnableDevelopmentSimulation=true
PublicPaymentLinks__IsolatedTestDatabaseConfirmed=true
```

Optionally configure `PublicPaymentLinks__DevelopmentNetsDemoUrl` with a freshly generated public **test** URL from the official [Nets demo store](https://shop.easy.nets.eu/) (switch **Live off**, enable Hosted under Payment settings, add fictional products, then proceed to checkout). Only HTTPS `test.checkout.dibspayment.eu/hostedpaymentpage/` is allowed. No real card details should be entered; use Nets' documented test cards and synthetic information only. The optional demo opens in a new tab; it is a separate, expiring order owned by the demo and its return URL goes to the demo shop, not FastaSys. It cannot confirm, reconcile, or change any FastaSys balance. Never commit or distribute a specific demo session URL.

1. Complete a fictional adult signup and confirm the reviewed price. On the confirmation page, open the payment link or use the same link in the test email preview. The preview is never sent.
2. Select Pay online. The API revalidates the protected capability and current outstanding amount and returns a simulation-only response, without creating an invoice or payment. The simulated screen displays the current ticket lines from the database, the canonical signup total (including any additional charges), already paid, outstanding balance and zero charged. You may open the optional hosted Nets demo separately, then return to the simulator.
3. Choose approved, declined, or cancelled. Approval displays a clearly marked simulated thank-you screen and receipt preview; it does not mark the signup paid. Reopening the link rechecks the unchanged ledger. No receipt is actually sent.

Both simulation switches and the existing preview switch are required in Development; frontend simulation additionally requires dev mode and localhost. Production cannot start a payment or display a simulated checkout. There is deliberately no simulated provider callback, no financial ledger write, no actual mail dispatch and no real card field in FastaSys. Confirming a real test transaction and automatically returning from an external provider require separate authenticated sandbox access and a configured return URL; a shared demo payment must not be used as a persistent integration endpoint.

The itemized signup preview and local simulation preserve exact DKK values, including øre. They are UI-only and do not settle an account. The separate ForeningLet staff pilot uses the existing whole-DKK payment ledger and rejects fractional-DKK amounts; no production provider is activated by this preview.


## Verified payment reconciliation

After the approved production checkout is active, set `PARTICIPANT_CHECKOUT_VERIFIED_RECONCILIATION=true` to enable the bounded read-only ForeningLet history worker. It requires the same stable account reference and DKK account, and processes only real checkouts created for a confirmed signup with a captured prepaid balance. The external invoice/member identity, exact whole-DKK payment, current signup/amount/balance, and single local pending row must all agree. An atomic local transaction updates the canonical participant prepaid amount and payment receipt exactly once. No webhook or return URL is trusted as proof.

Partial payments, refunds, multiple/uncertain rows, unavailable historical window, changed signup/balance, and old staff-pilot rows are not credited automatically. History read failures can be retried; ambiguous evidence requires finance review. Never blindly delete an unpaid payment link when switching provider: verify that the old invoice cannot be paid before releasing its pending attempt. No automatic refund, GoMember request, or external cancellation is implemented.

The checkout status becomes settled only from the actual local balance. Configure and verify provider activation and reconciliation separately; production test signups and real charges are not necessary for CI, which uses a scripted provider with real PostgreSQL.


## Switching provider or releasing an already closed invoice

Finance staff with the existing participant-payment management privilege can inspect hosted attempts under **Betalinger / Payments** on the participant page. The view shows provider/account, invoice and local transaction reference, never the secret checkout URL. To release a known pending invoice, first independently verify in the original provider that it is permanently closed and unpaid, then explicitly attest this and record a reason. The local attempt becomes Cancelled with actor/date/reason retained; the participant's amount paid is unchanged. The same Fastasys link can enqueue a fresh checkout on the next visit when a supported provider is configured. No provider request, cancellation or refund is triggered by the release action itself.

An uncertain creation with no verified invoice, a completed payment, or a stale/incorrect invoice cannot be released. Finance must resolve ambiguous receipts manually. Switching to GoMember still requires an actual tested GoMember adapter and credentials; the provider-independent links and local pending guard do not invent that integration.

The slow provider can take 30–90 seconds; the background checkout allows a bounded 90 seconds per provider request with a five-minute lease. Confirmation and public polling never wait for those external calls. A timed-out provider write still requires review rather than blind recreation.
