# Board-game awards: tally and remaining integration

Fastasys can show the results of one award category from a private
snapshot. This does not open an election or accept ballots.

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

## Viewing an existing result

In Fastasys use **Aktiviteter → Brætspilsafstemning**. Admins can open
the page. Grant **Brætspilsdommer** explicitly to any other role
that should see it; editing activities, lending board games, or viewing
scenario votes does not grant this ability. The page and its API expose
aggregate results only. There is no write endpoint.

An operator can load one edition's results by configuring
`BoardgameVoting__SnapshotPath` with an **absolute path to a private,
read-only-mounted JSON file outside the web root** in the API container.
This is not a public upload; do not commit a real file or put it in the
frontend or a public bucket. The format is:

```json
{
  "year": 2026,
  "games": [
    { "id": 101, "title": "Game A" },
    { "id": 102, "title": "Game B" }
  ],
  "ballots": [[101, 102], [102]]
}
```

With no path configured the page reports that no ballot data has been
loaded. An empty `ballots` array represents an edition with zero votes
and no winner. An unreadable or invalid configured file yields an
unavailable state, rather than misleading zeros. Replace a snapshot
atomically, then refresh the page. The API does not fetch ballots from
another system automatically or collect new votes yet.

### Building a snapshot from a trusted archive

Use a read-only copy of the wanted edition's legacy database, not the
live Fastasys database. The legacy candidates were activities with
`type = 'braet'`. The legacy ranking table groups by `participant_id`,
but participant IDs are not needed in a snapshot. From the old MySQL or
MariaDB database, export these two queries with `mysql --batch --raw
--skip-column-names` (or equivalent) to `games.ndjson` and
`ballots.ndjson` respectively. The intermediate outputs have no voter
identifiers. Treat the ballot file as private nonetheless.

```sql
SELECT JSON_OBJECT('id', id, 'title', navn) FROM aktiviteter WHERE type = 'braet';
```

```sql
SELECT CONCAT('[', GROUP_CONCAT(boardgame_id ORDER BY ranking SEPARATOR ','), ']')
FROM boardgame_rankings GROUP BY participant_id;
```

Before exporting, confirm the archive is for the intended year and that
each participant group has unique, consecutive ranks from 1 through at most
5. If not, stop and resolve malformed records; do not invent or silently
drop ballots. A game ID not in the candidate export, duplicate selections,
unexpected fields, or an over-size import also fail validation in Fastasys.
Then assemble the file (set the year to match the archive):

```sh
jq -n --argjson year 2026 --slurpfile games games.ndjson --slurpfile ballots ballots.ndjson \
  '{year: $year, games: $games, ballots: $ballots}' > boardgame-award.json
```

A future app voting workflow can replace this deployment-only reader with
persisted edition/category ballots under the same read contract without
changing the tally or exposing ballots to the results UI.
