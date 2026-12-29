# Communications and support boundary

Communications owns the versioned mail template catalogue, validation/preview, revision-controlled overrides, newsletter history, support ticket/message records and process-local mock mail/SMS history. Existing route/controller names, template read/edit permissions and current authenticated legacy endpoint behavior remain unchanged. Existing notification endpoints remain mock-only; the opt-in staff account welcome flow below can use a separate configured SMTP transport. No SMS gateway, push adapter, dispatcher or external provider is enabled by default.

Signup owns the confirmed-signup event and the eligibility, language and held-intent staging rules. It requests template availability via the Communications contract without accessing template definitions. Its non-sendable record still commits with the signup under the existing transaction and contains no destination or rendered body. Newsletter recipient count uses the Participants fact (all current rows, including annulled rows, exactly as before). Support uses the existing shared-EF user identity projection and foreign keys, not user administration. Shared EF remains transitional. Angular's existing mail-template screen/API is under the Communications feature and keeps the existing routes/guards.

**Pre-existing limitations, not fixed or shipped as production messaging in this refactor:** `NewslettersController`, `TicketsController` and `NotificationsController` use generic authentication, not dedicated communication/support permissions. `TicketsController.CreateTicket` and `AddMessage` accept a caller-provided UserId instead of deriving the author from authenticated identity. `MockNotificationService.SendEmailAsync` and `SendSmsAsync` record mock message data and log recipient/subject or phone/text; review privacy, authorization and retention before any real integration. Newsletter creation stores a historical sent timestamp and count, not actual delivery. The SmsLog model has no active workflow and there is no push adapter. These are separate follow-up scopes (#153/#279), not new functionality in #342.

## Staff account welcome mail

When creating an active staff account, a welcome email is selected by default; administrators may uncheck it to set a password manually. The create modal always creates active accounts; activation/deactivation is available only when editing existing accounts. This is the first actual mail delivery flow; all existing mock notification endpoints remain simulations. The Danish **user-welcome** template is resolved from the catalog and any saved override. Preview uses synthetic values only. A 20-character cryptographically random temporary password is BCrypt-hashed in the user record, expires after 48 hours, and must be replaced before a full session token is issued. It and the rendered message are passed directly in memory to authenticated SMTP with mandatory STARTTLS. No durable mail queue or message history stores these values. The receiving mail provider and recipient's mailbox naturally retain the email; using a short-lived password limits, but does not eliminate, this risk.

The account is persisted before mail submission. SMTP success means the relay accepted it, not that a recipient read it or that it reached their inbox. A failed or unconfirmed submission returns the created account with a separate failure status; an administrator should edit that account and set a new password rather than re-create it or reuse the old temporary credential. The features are disabled unless configured, and no new account is created if welcome mail was requested while disabled or the HTTPS login URL is missing.

Set the following **API-container runtime configuration** (the Docker Compose environment aliases are shown), never commit actual credentials or configure them in staging:

| Environment variable | Purpose |
| --- | --- |
| TEMPLATE_MAIL_ENABLED | Explicit consent to send (default false) |
| TEMPLATE_MAIL_HOST | Trusted mail relay hostname |
| TEMPLATE_MAIL_PORT | STARTTLS port (default 587) |
| TEMPLATE_MAIL_USERNAME | Dedicated authenticated sender |
| TEMPLATE_MAIL_PASSWORD | Sender's secret, stored outside Git |
| TEMPLATE_MAIL_FROM | Sender address |
| TEMPLATE_MAIL_LOGIN_URL | Absolute trusted HTTPS login URL without query/fragment |

Test from an isolated SMTP relay to a synthetic mailbox before enabling production. The API does not send on existing account edits or on template preview/save. If live SMTP is not configured, ordinary account creation still works without the checkbox. Rolling back the password migration revokes and deactivates still-pending temporary accounts instead of letting an older application accept their emailed passwords as ordinary credentials.

### Coolify configuration and troubleshooting

For a deployment using `docker-compose.coolify.yml`, add the `TEMPLATE_MAIL_*` environment variables above to the Fastasys application in Coolify, as runtime variables (not build arguments). Enable `TEMPLATE_MAIL_ENABLED=true` only after confirming the dedicated sender and HTTPS login URL. Use the actual authenticated SMTP relay hostname (hostname only, not a URL) and STARTTLS port 587 unless the mail administrator confirms another STARTTLS port. Do not use implicit TLS port 465 with this transport. Redeploy the API container after changing runtime settings; merely adding them in the Coolify UI does not change an already running process.

SMTP and login URL errors are separately reported to the creating administrator before any account is persisted. An SMTP setup error means a disabled flag, missing or invalid relay host/port, sender, username or password; a login-URL error means the configured public HTTPS login address is missing or invalid. The built-in catalog contains the Danish template, so no manual template creation is required. A mail marked failed after account creation instead means the relay submission could not be confirmed (check reachability, authentication and relay logs without exposing credentials); the account exists and can be edited to set a fresh password. Configuration values and rendered mail content are never returned by the API or logged by the sender.
