# Fastasys: activities and teams design brief

Use the existing Fastasys project in Google Stitch. Add proposals without replacing
existing screens. Work with synthetic data, Danish labels, the current Fastasys
shell, design tokens, and shared tables, inputs, buttons, dialogs, and notifications.
Show desktop and mobile layouts with visible keyboard focus. Preserve current
functional fields and role boundaries. The ideas below are design proposals, not
promises that the related features are already implemented.

## Views

- **Alle aktiviteter:** a compact, searchable table with current filters, state
  and schedule count. Offer one **Opret aktivitet** button on the page for editors.
  Keep **Aktivitetsindstillinger** behind its separate permission.
- **Alle hold:** activity, occurrence, team, booked room, start/end, and occupied
  places split by player and game master; filters for day, activity and location.
  Make empty and cancelled states clear and link back to the occurrence.
- **Aktivitetsdetalje:** retain practical information, omit raw IDs, and reserve
  space for activity artwork. Show occurrences with time, common meeting room,
  number of signup wishes, number awaiting assignment, and actual team seats.
  Offer **Opret hold** and a keyboard- and touch-accessible **Tildel hold** action
  that explains capacity and conflicts. Dragging, if retained, is optional.
- **Opret/rediger aktivitet:** share a form between create and edit; clearly mark
  required fields and identify missing or invalid values beside the relevant field.
  Keep entered data after an API rejection, with a specific notification where
  available. Reserve artwork upload with preview, alt text, replace, and remove.
- **Opret/rediger/aflys afvikling:** show day/time and the shared meeting room.
  Distinguish the shared meeting room from each team's booked room. Maintain
  existing unassigned records without inventing a room. Dialogs use one row of
  actions. Cancellation is a separate confirmation, not a browser prompt.

## Data flow to preserve

- An activity can have several occurrences (afviklinger), each with its own
  signups and one or more teams (hold). Wishes and actual team seats are not the
  same count. Show assigned and unassigned counts separately. Exclude annulled
  participants when calculating counts meant to represent active signups. Team
  movements should be atomic so an unsuccessful assignment cannot unseat someone.
- A game-master briefing belongs to an occurrence, with its own optional
  start and room. Propose 30 minutes before the occurrence only when the organizer
  chooses to add a briefing. The personal program shows it only to assigned game
  masters, not to people who merely signed up or request a game-master position.
  Keep staff rosters and briefings out of anonymous public program data.
- Prefer one Fastasys-managed activity image, with a narrow public projection for
  eligible published activities that WordPress and the app can consume later.
  Keep any legacy external ID needed by existing API clients while omitting it
  from staff screens. Upload limits, file validation, public visibility, and
  image replacement must be enforced by the API, not only in the design.

## First Fastasys implementation

The organizer views keep the existing Fastasys shell and permissions. Search and
filter the two lists; on the activity detail, use **Tildel hold** for an eligible
unassigned wish. The server verifies the wish, role, current team allocation
and capacity before creating a seat. The new picker adds a seat only; existing
seat moves are a separate operation.

An organizer can enter a briefing time and room on an occurrence. Briefing
details are currently available to authorized staff on the activity; the mobile
participant's personal program is not yet connected. An optional activity image
can be uploaded, replaced or deleted, with explicit public opt-in. WordPress and
the app are not configured here to consume the new image endpoint.

Content warnings are plain text, one per line, entered separately for Danish
and English. They appear in the activity header and in the public activity
catalog for visible non-system activities. `GET /api/signup/activities` returns
`contentWarnings: { da, en }` on each activity. The catalog does not expose
internal notes. WordPress still needs to consume the catalog.
