# Fastaval and Fastasys: domain guide

Fastaval is the event. **Fastasys** is its administration system; **Infosys**
is the legacy system. The **Fastaval app** is the participant-facing app, not
another name for Fastasys.

| Term | What it means in practice |
| --- | --- |
| **Alea** | The association behind Fastaval, with responsibility beyond a single event. In Fastasys finance flows, only authorized Alea finance users reconcile takings and correct wrong or duplicate participant payments. |
| **HAG** | **Hovedarrangørgruppen**, the group responsible for coordinating the current event across areas. Use **HAG-kontakt** in Danish and **HAG contact** in English for an area's liaison; do not label it “HA-kontakt”. |
| **Arrangørområde** | A team with a responsibility at Fastaval (e.g. information, an activity program or the bar). **Områdeansvarlige** lead the team. A shared area email is distinct from an individual's account. |
| **Frivillig** | A volunteer, not an employee. Being an organizer, area lead or volunteer is not by itself a Fastasys permission. A limited duty such as handout or check-in should not expose unrelated personal or finance data. |
| **Deltager** | A participant. Their individual payment history belongs on the participant record; economy views use aggregate figures and reconciliation. |

For the real organization, start with [Organisationen Fastaval](https://www.fastaval.dk/organisationen-fastaval/),
[Hovedarrangørerne](https://fastaval.dk/hovedarrangoererne/) and its
[Arrangørhåndbog and resources](https://www.fastaval.dk/guides-og-ressourcer/).
These explain how the event is run; they are not the source of software
permissions or a list of people to seed into the database.

## Keep these distinctions in the code

- **Area vs. year:** identity, name and shared email are catalog data.
  HAG contacts, area leads and notes can change by year. The active year
  comes from the convention start in the central signup settings. Do not
  add a local picker that also changes the active year or fall back to the
  browser's calendar year. Explicit year filters for historical reporting
  are a separate feature.
- **Contact vs. access:** a display name can stand alone. Linking a user
  does not grant rights. The budget authorization checks the account, role
  and area relationship on the server.
- **Budget vs. actual:** not every area owns a budget. A shared entry
  such as admissions can belong to finance/HAG without a fake area.
  A proposal does not replace an approved budget until authorized approval;
  neither is a booked expense or a registered payment. See [the budget
  workflow](budget-workflow.md).
- **Attendance vs. registration:** no-show is an after-event dashboard statistic,
  not a participant field. The dashboard starts counting on the first day after the
  configured convention end in Copenhagen. Count non-annulled registrations made
  by the end date with a positive recorded payment and no check-in. Until then,
  the number is unavailable, not zero. Historical flags are not used in reports
  or to block a checked-in participant.
- **SMS vs. app notifications:** do not reuse the old SMS flag as a push
  subscription. App notifications need a separate registration from the app.
  The historical columns and the legacy signup-template mapping are retained
  for compatibility.
- **Legacy parity:** check the corresponding Infosys workflow before
  replacing it. Keep working actions and historical data unless the team
  explicitly chooses to retire them. Note deliberate differences in the PR.
