# Signup dates

Users with Signup Settings access can set the signup calendar under
**Tilmelding → Indstillinger**. The first and Junior opening fields are
date-and-time inputs (seconds supported) in Europe/Copenhagen. The public
status represents the opening as a UTC instant independently of the server
and browser settings. 1 December at 00:00 in Copenhagen is 30 November at
23:00 UTC. Regular opening times skipped at the spring clock change cannot
be saved; an ambiguous autumn time refers to its second occurrence.

The ordinary deadline is inclusive. Late signup, when a convention end is
configured, continues through its last day in Danish time. Otherwise the
ordinary deadline is the final day. Without a configured opening and ending
date the schedule stays closed. Clearing the opening time disables scheduled
opening. The internal staff preview does not use this calendar as an access gate.

On upgrade a legacy ON switch and date can still open at Danish midnight,
subject to the same ending-date rule. A legacy OFF switch or missing row
cannot open automatically. Saving dates replaces the legacy mode; the saved
Copenhagen opening time is thereafter authoritative, including a deliberate
blank. Existing deadlines and conditions for Junior remain separate, with
Junior closed while the main signup is closed.

Each date save carries the editor's last read revision. Changing convention
dates affects age and eligibility calculations without moving already
scheduled activities. The additive migration does not import content or
enable a public rollout. A rollback removes the time-of-day value and leaves
schedules explicitly saved with the new editor closed under the old switch.
