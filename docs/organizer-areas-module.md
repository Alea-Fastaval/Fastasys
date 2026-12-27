# Organizer areas module (#336)

- `Modules/OrganizerAreas/Catalog` owns the global catalog and per-year HAG contacts, named leads, organizer memberships and notes. Current-year/admin guards, historic assignments, protected system IDs and archival restrictions are unchanged. The neutral area-usage projection supplies budget and participant dependencies without moving finance or participant writes.
- `IOrganizerAreaFacts` supplies active participant/signup options, area names (including archived areas for historic finance), and year-specific memberships. The budget consumer continues to require actual user privileges and active users; HAG contacts alone confer no area access and organizer membership is not a lead assignment. There is no current Hero Force or annual-calendar area-catalog dependency, so no speculative connector was added.
- `Directory` owns reporting titles and the two reporting fields on the shared participant row. Its serializable update retains the existing HTTP policy, validation and intended conflict response (including Npgsql’s wrapper for serialization failures); the pure hierarchy check also sees hidden/inactive links. Shared EF entities and existing serialized area responses are transitional, not separate database ownership.
- Angular catalog and directory screens share a typed feature API/public entry; routes, UI, translations and permission guards remain unchanged.

Evidence: existing catalog/role/annual-history PostgreSQL and directory tests, plus one PostgreSQL test proving opposing reporting updates cannot both commit.
