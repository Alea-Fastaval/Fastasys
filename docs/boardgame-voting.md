# Board-game awards: tally and remaining integration

This change ports the ranked-choice tally for one award category. It does
not open an election, accept ballots, or grant jury access yet.

Infosys stored a single top-five ranking per participant and calculated
placements using runoff transfers. Fastasys accepts any length up to the
category's eligible set. Each ballot initially counts for just one game.
When that game drops out, the ballot moves to its highest remaining
choice, if any. Counts at each preference rank break elimination ties.
An unresolved tie shares a place; games in that tie are removed together
before any transfers. A category without ballots has no winner. The
number of ballots a game appears on is shown separately from its place.

## Before enabling voting

- Use an explicit eligibility source for games actually played. Schedule
  requests and seat allocation alone are not proof of play. Decide how
  play outside a staffed schedule is recorded or attested.
- Store one ballot per participant and award category, accept changes only
  while voting is open, and validate eligibility again on the server.
  Reuse verified participant identity, not a participant ID supplied by
  the browser or a signup edit token with broader access.
- Keep jury views separately authorized. Raw ballots should expose only
  the information required by the jury; never expose them in public
  rankings. Define category setup, reopening, and publication separately.
- Confirm whether the legacy runoff is intended or whether the award
  needs a different normalization against the number of people who played
  each game. The latter requires a reliable denominator, which the
  legacy ranking alone does not provide.
