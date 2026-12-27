# Annual calendar boundary

AnnualCalendar owns the entries, their date/title/category rules, editor operations and anonymous public projection. The existing active convention year is resolved from central convention/signup settings, not owned or duplicated by the calendar. Actual current user and role/grant checks stay in shared Security; only an active Admin with the signed Admin role may change publication. Calendar editors maintain entries without changing visibility; revoked grants take effect with the existing access behavior.

Public reads select published entries for the effective year only, with the same limited DTO (no stamp or private draft), Copenhagen date and no-store response. Staff CRUD retains the active-year restriction, validation, optimistic concurrency stamp and single SaveChanges. Shared EF remains transitional. No new DI registration is required for these existing controllers.

Angular's existing annual-calendar feature owns typed public/admin HTTP operations and the date formatting shared by its two lazy screens; both lazy route entries, authorization, filters and display remain unchanged.
