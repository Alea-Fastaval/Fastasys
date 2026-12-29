# Runtime configuration

This inventory describes the Compose files in this repository, not a live Coolify application. `docker-compose.coolify.yml` has 22 unique external variable names; the local `docker-compose.yml` has 27. Coolify may show the same name separately under Production and Preview. Compare each environment with the **deployed revision** before removing an entry: a duplicated name in the UI is not a duplicated Compose mapping.

## Production (Coolify)

Configure the following as runtime values, not build arguments. Only the API receives the mail, checkout and JWT settings; PostgreSQL, the migration job and the API share the database credential. The frontend receives none of these secrets. Blank defaults mean not configured; do not copy any actual values into a ticket or this file.

| Variable | Default | Required when / use |
| --- | --- | --- |
| `POSTGRES_PASSWORD` | required | Database bootstrap/connection; do not replace the live value simply to clean up configuration. |
| `JWT_SECRET` | required | API signing secret; preserve existing sessions and isolation. |
| `TEMPLATE_MAIL_ENABLED` | `false` | Explicit opt-in for real authenticated SMTP. |
| `TEMPLATE_MAIL_HOST` | blank | SMTP hostname for welcome/confirmation mail. |
| `TEMPLATE_MAIL_PORT` | `587` | STARTTLS port; omit if standard 587 is correct. |
| `TEMPLATE_MAIL_USERNAME` | blank | Dedicated SMTP account. |
| `TEMPLATE_MAIL_PASSWORD` | blank | SMTP app password (secret). |
| `TEMPLATE_MAIL_FROM` | blank | Authorized sender address. |
| `TEMPLATE_MAIL_LOGIN_URL` | blank | Trusted absolute HTTPS login URL for staff welcome links. |
| `SIGNUP_CONFIRMATION_DISPATCH_ENABLED` | `false` | Real saved-registration confirmation worker. |
| `SIGNUP_CONFIRMATION_PRODUCTION_APPROVED` | `false` | Separate production release approval for that worker. |
| `SIGNUP_CONFIRMATION_PUBLIC_BASE_URL` | blank | Trusted Fastasys public HTTPS origin for internal payment links, without a path. |
| `SIGNUP_CONFIRMATION_REGISTRATION_URL` | blank | Actual public registration HTTPS URL. |
| `SIGNUP_CONFIRMATION_CONTACT_EMAIL` | blank | Monitored registration-support address, not the no-reply sender. |
| `FORENINGLET_API_USERNAME` | blank | Approved ForeningLet service account. |
| `FORENINGLET_API_PASSWORD` | blank | ForeningLet API credential (secret). |
| `FORENINGLET_ACCOUNT_REFERENCE` | blank | Stable internal reference to the actual provider account; do not change between festivals. |
| `FORENINGLET_ACTIVITY_ID` | `0` | Actual current festival activity identifier when creating checkout. |
| `PARTICIPANT_CHECKOUT_ENABLED` | `false` | Participant checkout creation. |
| `PARTICIPANT_CHECKOUT_PRODUCTION_APPROVED` | `false` | Separate production release approval for checkout. |
| `PARTICIPANT_CHECKOUT_ACTIVE_PROVIDER` | `ForeningLet` | Optional override of active provider; leave default for ForeningLet. Unsupported provider fails closed. |
| `PARTICIPANT_CHECKOUT_VERIFIED_RECONCILIATION` | `false` | Bounded verified reconciliation; enable only with approved checkout/account. |

Use the existing public payment and mail guides for the actual activation conditions: [ForeningLet](foreninglet-payment-pilot.md), [checkout/reconciliation](public-payment-links.md), [confirmation worker](signup-confirmation-outbox.md) and [staff welcome email](communications-module.md). Enabling one feature is not approval for another. Keep the API's persistent `api-data-protection` volume: payment links and protected mail queue data depend on its key ring. The `postgres-data` volume is separate and must also be preserved.

## Local-only external aliases

`docker-compose.yml` uses Development with an optional local database password and development JWT configuration. It shares 19 aliases with the production file, but omits `JWT_SECRET`, `PARTICIPANT_CHECKOUT_PRODUCTION_APPROVED`, and `SIGNUP_CONFIRMATION_PRODUCTION_APPROVED`. The following eight aliases map to **isolated test** controls and are not referenced in the current production Compose file:

| Variable | Default |
| --- | --- |
| `ONLINE_PAYMENT_PILOT_ENABLED` | `false` |
| `ONLINE_PAYMENT_PILOT_ISOLATED_TEST_ACCOUNT_CONFIRMED` | `false` |
| `ONLINE_PAYMENT_PILOT_TEST_PARTICIPANT_ID` | `0` |
| `ONLINE_PAYMENT_PILOT_USE_PARTICIPANT_CONTACT` | `false` |
| `ONLINE_PAYMENT_PILOT_ACTIVE_PROVIDER` | `ForeningLet` |
| `PARTICIPANT_CHECKOUT_ISOLATED_TEST_DATABASE_CONFIRMED` | `false` |
| `PARTICIPANT_CHECKOUT_ISOLATED_TEST_ACCOUNT_CONFIRMED` | `false` |
| `SIGNUP_CONFIRMATION_ISOLATED_TEST_DELIVERY_CONFIRMED` | `false` |

Never enable a local pilot or isolated-test gate against a production database, account or recipient. These separate flags are safety controls, not redundant aliases.

## Audit and cleanup procedure

1. Record the deployed Git revision, migration state, healthy services and protected volume identities. Read its Compose files, not merely `main`. Inventory **names, scope, runtime/build flag, and whether a value is configured** in both Production and Preview; no values or unredacted screenshots. Review any Coolify-generated names independently of Fastasys aliases.
2. Classify each name as referenced, local-only, platform-managed/generated, or unknown. The eight local-only aliases above are candidates for removal from the production application only if the deployed revision and manual container overrides do not consume them. Unknown names are not automatically obsolete. Do not remove direct .NET configuration overrides without checking their purpose and effective scope. Do not use resolved `docker compose config` with live credentials in logs or tickets.
3. For an already deployed installation, keep the same names for the existing runtime values. If an operator identifies a deprecated alias, first confirm the replacement alias is supported by the deployed revision and use the same value inside the authorized secret manager. Confirm the new configuration after deployment before removing the obsolete name. The above inventory does not establish any live alias is obsolete; no mass deletion, rotation, or persistent-volume reset.
4. Disable preview deployments if they are unnecessary. Otherwise verify independent database, JWT and key-ring storage and disable all live provider/mail credentials and approval flags. Never rely on missing Preview values alone: [Coolify preview deployment documentation](https://coolify.io/docs/applications/deployments/preview-deployments) describes preview settings and fallback behavior. Verify explicit isolation before starting a preview; see the [private staging runbook](staging-environment.md).
5. Have the operator approve the exact names/scopes to remove. Recreate the API only in the normal controlled deployment, then check migrations, health, staff login, staff preview, synthetic mail delivery and the approved checkout/reconciliation behavior. Do not start a live payment or send a real participant mail merely to test cleanup. If health fails, restore the previous runtime configuration and release using the approved rollback procedure; keep both volumes.

A runtime-editable SMTP configuration is a separate implementation decision in #436. Until it is built, changing the existing environment values requires recreating the API. A future design must keep bootstrap secrets and a durable external encryption key outside the database, validate destinations, restrict administration, use write-only credentials, and audit changes without values. Keep the existing environment fallback during a reviewed migration; do not delete the variables beforehand.
