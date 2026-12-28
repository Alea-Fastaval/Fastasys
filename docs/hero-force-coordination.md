# Hero Force coordination

**Hero Force → Coordinate Hero Force** requires the existing Hero Force
management privilege (or Admin). It uses the real signup availability
categories and lists registered dates, periods and optionally categories.
The staffing table counts active assignments separately and can show only
tasks with vacancies. A coordinator can create categories and shifts,
assign a registered volunteer or enter a known participant ID, and
remove assignments.

Shifts use Copenhagen time in the editor. Availability is a preference
list, not an assignment and not an automated match. The server rejects
overlapping Hero Force assignments, clashes with assigned time-exclusive
activities, and over-capacity staffing; repeated assignments do not create duplicates. Existing
scaffold categories and shifts remain; newly created shifts are linked to
a real category explicitly, never by guessing from a name or ID.

## Staffing requests and programme consistency (#306)

An area request records its requested helpers, task start/end (at most three
hours), description and meeting place. Planning copies these details to a
shift, with separately chosen capacity and category; editing the request
does not silently modify an already planned shift. A request with planned
shifts cannot be deleted. The overview keeps requested, planned, assigned
and vacant numbers separate.

New shifts have an explicit task start and a calculated arrival 15 minutes
before it. Existing shifts are not retroactively moved by the migration:
the stored interval remains their known occupied period. Editing a legacy
shift's times explicitly establishes a task start. New assignments require
an active participant with an entrance ticket on the task's Copenhagen
calendar date (partout within the configured convention dates; reserve
tickets and sleeping tickets do not qualify). Repeating an existing
assignment is idempotent and does not recreate or move it.

All actual active game blocks, including additional play blocks, participate
in overlap checks. Signup wishes alone never block. A transaction-scoped
PostgreSQL programme lock serializes Hero Force assignment/editing and the
activity schedule/team write paths; activity writers keep their existing
ordered schedule-row locks and take the programme lock before reading
conflicts. The shared conflict rule uses the occupied window from arrival
to end and a half-open interval, allowing a game to end exactly at arrival.
Moving or restoring an occurrence or adding a seat rejects relevant hero
blockers without deleting existing allocations. The API returns the
blocking people, tasks and times.

The existing authorized participant programme and printable sheet both
read the same live Hero Force allocation projection, including task
arrival/location and the contact instruction on the sheet. Participant-owned
self-access and publishing/delivery still require the separate decisions in
#154. No public access, reminder email, push or SMS has been added.
