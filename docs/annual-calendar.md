# Fastaval annual calendar

- **Årshjul** in the sidebar opens `/aarshjul`; the same URL is shareable with visitors who are not signed in. It shows the centrally active festival season, only published entries, and dates as Copenhagen calendar dates regardless of the viewer's time zone.
- **Admin → Årshjul** shows drafts and published dates in the active season. Create a point, edit it in the side drawer or delete it with confirmation. Add a Danish title, date, and category. English text, descriptions, an end date, and a Danish local start time are optional. If English text is not supplied, the calendar shows the Danish text.
- An item stays private unless an administrator checks **Vis i det offentlige årshjul** and saves. Uncheck and save to remove public visibility without deleting the point.
- The migration creates the table but does not publish or seed internal planning material. Transfer items from the approved planning document as drafts and review their text before publishing. Stitch sample labels and dates are not schedule data.

## Design and verification

[Google Stitch prototype](https://stitch.google.com/projects/14659525047326433286): editorial ivory/amber public timeline, next deadline, category filters and month links; administration uses the existing Fastasys controls and NG ZORRO table and drawer.

The public API is `GET /api/public/annual-calendar`. It never returns draft or administrative fields; the edit API requires a currently active Admin. An automated PostgreSQL test verifies permissions, the active season, private-by-default behavior, edit/publish/unpublish/delete, time zone and stale edits.
