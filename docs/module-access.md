# Module access

The sidebar is an access hint, not an authorization boundary. Hide a link when the
account cannot open its route, and hide groups with no available children. Guard
direct navigation too, and enforce the underlying action and data scope in the API.
Keep dashboard access for signed-in accounts and the published annual calendar public.

For participants, activities, rooms, food, accounting, Hero Force and board games,
prefer the existing module keys. An edit key includes the matching view access.
Use the separate keys when a workflow has different access rules (for example map
editing, food distribution, board-game loans, budget approval and participant
payments). Do not use a general view right to grant access to data from another
organizer area, an outlet without a membership, or named Hero Force coordination data.

- Annual calendar: `annual_calendar_edit` grants access to the editor and its
  drafts. Only Admin can change whether an entry is published. Edits to or removal
  of an already published entry still affect the public calendar.
- Sales outlets: `sales_outlet_view` and `sales_outlet_edit` are available in the
  catalog. Existing memberships remain valid: a viewer reads their assigned outlet;
  a manager also manages its products. A role grant does not add outlet membership
  or turn a viewer into a manager. Only Admin manages outlets and their memberships.
- The admin access preview is read-only. Check both regular sign-in and preview
  for navigation and reads, and use regular test accounts to verify writes.

Changes to the production rights catalog need a data migration. Adding an entry
only to the Development seeder is insufficient. Registering a key in the catalog
does not assign it to any role or user.

### Holdlægger (Team Scheduler)

Assign **Holdlægger** (`team_assignment_edit`) to roles that place participants into teams. It allows reading the activities and teams, viewing karma on these staff screens, and adding or deleting teams or seats. This is separate from changing activity or session details and changing an existing team's room, which still require **Rediger aktiviteter**. A Holdlægger can update the karma type under Practical details without general activity editing and can also set it in the activity editor if they have both rights. Ordinary activity edits do not overwrite existing karma. Changing the global karma defaults still requires **Rediger aktivitetsindstillinger**.

The participant seat editor also requires **Rediger deltagere**, but editing a participant's signup wishes does not require Holdlægger. Existing teams and placements are unchanged. The production migration adds the permission to the catalog, without changing role assignments; appoint existing holdlæggere before their next planning session. Admin retains access. After a role change, users should sign in again to refresh their privileges.
