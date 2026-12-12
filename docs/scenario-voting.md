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
counts, not people or codes. Grant **View Scenario Votes** to the jury
role that should read them; the migration does not grant it automatically.
Issued ballots prevent deleting the associated session. A cancelled
session cannot accept more votes; recorded choices remain in the tally.

PDF generation and legacy `/vote` URLs are separate work (#198, #199).
The new flow does not accept existing Infosys codes or copy historical votes.
