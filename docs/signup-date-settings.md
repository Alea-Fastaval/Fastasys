# Signup dates

Users with the existing Signup Settings access can edit the six dates under
**Tilmelding → Indstillinger**. The separately saved opening switch remains
necessary. If it is armed and a date change would open ordinary or Junior
signup immediately, Fastasys rejects the change. Disarm it, save the dates,
and deliberately re-enable it when appropriate.

Date-only inputs, and the Junior opening time, follow Copenhagen time.
The ordinary signup deadline is inclusive; after it, signups are late, not
automatically closed. The payment deadline is a date, not a payment action.

On upgrade no dates or switch values are changed: the existing Convention
configuration is the fallback until the first date save. After that the
database is the source of truth, and a blank field is explicitly unset.
Each date save carries the version last read by that editor. Changing the
convention dates affects age reference and eligibility calculations, but
does not move any existing activities, rooms, attendance, or tickets.

The additive migration does not import content, change the signup switch,
or open the public form. A migration rollback discards the saved date
overrides and reverts to the deployment defaults.
