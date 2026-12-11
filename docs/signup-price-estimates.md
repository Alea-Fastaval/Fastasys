# Read-only signup price estimates

Infosys builds the final breakdown through `submit` and stores a submission file.
Fastasys still separates an explicit review (`submit`) from confirmation
(`confirm`), but the internal preview can show an estimate while editing without
creating a submission. Like the explicit review, estimates use the server's
form, prices, eligibility checks and already-paid balance.

- `POST /api/signup/quote` accepts the current `signup` form, `lang` and an
  optional `quoteAccess` for an existing participant. It returns amounts only
  once server validation succeeds. Detailed validation is shown at explicit
  review, not during typing. The estimate does not reserve anything and cannot
  be confirmed; only explicit review issues that separate token.
- A successful password-verified `load` issues a 30-minute, protected
  capability only for quoting that participant. Quote never accepts the
  participant's code, ID or email as credentials, and never modifies failed
  attempt counters. A locked account, changed code, invalid key or expiry
  requires loading again. The capability is kept only in the page's memory,
  sent only in the request body and never cached. The normal password checks
  still apply to review and confirm.
- Each deployment must use a separate ASP.NET Data Protection key ring.
  Replicas that already share a ring can continue serving each other's
  estimates; if not, an estimate from another issuer fails closed. It does not
  fall back to anonymous prices for a loaded participant.
- The API returns no breakdown, form contents, review token or participant
  identity. No submissions, participants or mail intents are written. It has a
  separate per-IP budget (`SignupClient:QuoteRequestsPerMinute`, default 60).
  Disabled signup windows still refuse quotes.
- The preview debounces edits, cancels and clears superseded estimates, and
  keeps review available when an estimate is unavailable. This interactive
  test route is still limited to the explicit local preview build.
- The staff preview in the signup menu uses the same form renderer and reads
  the saved form even when public signup is closed. It requires the existing
  signup management policy and never requests quotes, loads participant
  credentials, or submits registrations.
