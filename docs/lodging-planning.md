# Review the overnight planner

Design: [Fastasys in Stitch](https://stitch.google.com/projects/10977275784470490451/nodes/node_15011084001584592525). Related issues: #200 (assign places), #71 (nightly statistics). Use a development or staging database with synthetic people. This feature does not open participant registration or assign existing users new rights.

## Setup

1. Start the development stack described in the README and apply the database migration. Set the edition dates using the normal convention settings.
2. Admin can open the planner. For other users, grant **Se overnatningsplan** or **Rediger overnatningsplan** explicitly. Editing rooms still requires the separate room-edit permission.
3. In **Lokaler**, set a positive sleeping capacity and a dormitory type on the test rooms. Mark one ordinary room as the standard. Several physical rooms can have the same type. A positive-capacity room with no type still appears on the planner; classify it before assigning people with explicit preferences.
4. Use synthetic participants with sleeping ticket lines for the desired nights. For signup testing, use the existing development signup preview and configured form definitions. Do not copy real applicant notes into a test database.

## Walkthrough

- Open **Deltagere → Overnatning**. In the queue, choose a room on one row and verify that the corresponding capacity card changes immediately while **Gem** is still pending. Switch nights; the independent totals should remain visible. Saving at exactly full capacity is valid.
- Try to send one more person to the same full room and night. Review should explain the conflict, retain the draft, and block saving. The API also rejects a concurrent over-capacity save, without partially applying the submitted changes.
- Link two people who requested overlapping but not identical nights. Linking stores the planning group without adding any assignments. The group editor can propose a common room only on shared nights. Review before saving assignments.
- On a separate test, reduce a room’s sleeping capacity below the assignments already saved. The room editor shows what will be over capacity per night before confirmation. Confirming does not evict anyone. The overnight menu warning opens the conflict filter; move or release the affected assignments to resolve it. Counts are per room/night, not the number of unique people. Legacy overbooking can be repaired in steps, but no save can add occupants to a room/night that would remain over capacity.
- Ordinary lodging is a normal signup choice, not a fallback. Staff can manually assign an eligible participant aged 15 or older to an ordinary room they did not request; the selector marks that option, the wish is unchanged, and the same night/capacity rules apply. Under-15s still require Family.
- **Tildel standardpladser** is an explicit planner action. It covers eligible ordinary-only requests without unresolved notes or planning groups and leaves people pending if the configured standard room cannot accommodate their outstanding nights. This does not auto-approve special requests. Pending requests and actual overnight attendance are never counted as assigned beds.

- Confirm a test signup for two nights and assign a different room to each. In the participant's staff sheet preview, check that **Tildelte sovepladser** shows each saved date and room separately from purchased tickets. Pending requests, released beds and assignments for nights no longer requested are not shown.
- If a single-night sleeping ticket is offered for the night starting on the convention's last day, that night appears in the planner, capacity checks and participant sheet. It applies only to participants with that extra night on their signup; a whole-festival ticket alone still ends on the convention's last day.

This is a staff and signup-preview delivery, not a deployment or import. It does not open public signup, send participant sheets or change the participant app.

## Signup card photography

The preview currently uses illustrations; neither the room editor nor signup-page editor sets a card photo. The recommended follow-up is one optional approved image per dormitory **type** in **Tilmelding → Tilpas sider → Entré og overnatning**, not one per physical room. Allow a preview and removal, use a managed upload for the public form, and keep the illustration if no image is configured. Do not copy a staff-only room attachment into public signup automatically.
