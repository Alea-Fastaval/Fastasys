# The legacy participant award vote

Infosys `/vote` accepted a single-use code for a played scenario, showed
the activity and submitted a vote. On Fastasys, `/vote` opens the new
scenario ballot form (also available at `/scenario-vote`). There is no
login. A confirmation is shown only after a Fastasys vote is accepted.

Old `/vote/<value>` URLs navigate to the new form with no value or query
parameters forwarded. This includes the obsolete `/vote/done` path; a
bookmark must never look like an accepted vote. The legacy POST protocol
is not exposed. Previously issued Infosys codes and historical votes are
not migrated. Board-game rankings used a separate workflow in Infosys and
are tracked under #196.

This change does not redirect or change the old Infosys host. Change
distribution links only after new Fastasys ballots have been issued and
the Fastasys release is available.
