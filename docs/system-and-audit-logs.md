# Operations log and audit history

**Admin → Operations log** (`syslog_view`) shows controller responses with HTTP status 400 or above. It stores only the controller and action name, status, duration and UTC time. It does not collect URLs, request bodies, headers, IP addresses, identities or exception text. The queue is bounded and may drop diagnostic events under load or during a shutdown. Console logs remain independent. Successful requests and health checks are not stored. `SystemLog:RetentionDays` defaults to 14 (range 1–90). Use Prometheus for aggregate metrics/alerts and an external log backend for cross-service diagnostics instead of increasing collection here.

**Admin → Audit history** (`audit_log_view`) shows successful, authenticated staff writes in audited endpoints. Its rows contain the actor's user ID, UTC time, action and target record ID/type. No values, amounts, credentials or notes are copied. The user label is resolved from the current user record; deleting the account does not remove its historic events. The default Full Read-only role does not receive either permission. Public signup, background jobs and read-only access previews are outside this first version. Confirm the organization's retention policy for the audit history before deploying; the diagnostic cleanup does not delete audit rows.

To include a new workflow:

1. Add `[AuditChanges]` to the action (or controller for a whole CRUD group). Existing audited entity types then require no extra logging code. For a new type, add a stable name to the explicit allowlist in `CommittedAudit.Capture` and add a display label in both locales. Never add arbitrary field values to the audit.
2. Use tracked entity changes and `SaveChangesAsync`. Inserts with generated IDs use the real database ID. The audit insert occurs in the same PostgreSQL transaction; a surrounding transaction's rollback also removes audit rows. Bulk SQL and synchronous saves bypass this mechanism and are not suitable for audited endpoints.
3. Exercise the real endpoint with a synthetic actor, verifying both successful persistence and that a rejected mutation leaves no audit record. Test authorization separately for both views.

The draft's two migrations are replaced by one. If the abandoned draft was already migrated in a local test database, use a fresh disposable database when testing the replacement; do not delete or rewrite a shared database's migration history.
