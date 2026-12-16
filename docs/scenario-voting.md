# Scenario voting

Admins issue anonymous codes per scenario session from **Activities →
Scenario voting**. Share `/scenario-vote` and give one code to each
eligible player after play. Codes can only be seen when issued, so store
or distribute them securely. Creating another batch does not replace the
first batch. The vote opens after the scheduled end and closes at the
deadline set by the admin (displayed in Copenhagen time).

Voters review the scenario title and explicitly choose Yes or No. Doing
nothing is not counted as No. Redeeming a code records a single choice
even if requests arrive simultaneously. Results contain per-scenario
counts, not people or codes. Grant **Se scenariestemmer** (View scenario votes)
to the jury role that should read them. It is the existing
`scenario_vote_jury` privilege; changing the label does not change role
assignments. Ballot code issuance remains Admin-only. There is no
staff action to edit or delete a recorded choice.
Issued ballots prevent deleting the associated session. A cancelled
session cannot accept more votes; recorded choices remain in the tally.

Before dismissing the issued codes, select **Print or save as PDF**. In the
browser print dialog, select A4 or **Save as PDF** and disable headers and
footers for cut sheets. The QR opens the public vote page; the voter types
the individual code printed on the slip. Do not share the combined PDF
outside the issuing team. No codes are sent to a QR service or recovered
from the database. This supports scenario ballots; printable board-game
ballots still need the authorized issuance workflow from #196.

The legacy `/vote` URL is separate work (#199). The new flow does not
accept existing Infosys codes or copy historical votes.
