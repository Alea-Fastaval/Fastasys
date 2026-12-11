# Staff preview after check-in

Infosys' `ParticipantController::showSignupDetails` used the current
participant record and rejected annulled participants. It did not require a
separate submitted form. It authenticated the participant by code; this
Fastasys change is **staff-only** and does not recreate external access.

A confirmed Fastasys signup still qualifies as before. Without one, the
preview is available only when staff completed check-in, it has not been
undone, the participant is not an annulled participant or a no-show, and
no Fastasys signup is linked to that participant. The preview labels this
case as staff check-in, not as confirmation. It is read-only and shows
only the existing participant-facing projection.

An incomplete linked draft does not qualify, even after check-in. A new
draft without a participant ID is not a participant record and cannot be
matched, granted access, or merged into a participant by e-mail, name,
payment, or ticket. This does not establish provenance or the eligibility
of imported/manual records before check-in. Room assignments, dates of
participant-facing delivery, and public access remain outside this change.
