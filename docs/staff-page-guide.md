# Fastasys staff pages: layout and components

Use **Admin → Komponentoversigt** (`/user-management/components`) as the
reference for controls, including button states, tables, forms, cards, icons
and feedback. Its [source](../frontend/src/app/features/user-management/component-catalog/component-catalog.html)
is available without running the app. A Stitch reference can define page
content, hierarchy and workflow; use Fastasys controls, colors and shell to
implement it. Label any prototype behavior that the PR does not implement.

## Default page structure

1. **Keep the shell padding.** Normal staff routes render inside
   [`.content--staff`](../frontend/src/app/app.scss), which supplies the
   responsive margins. Do not add a second outer gutter. Left-align the
   title and content to that edge; a narrow form may have a max width
   but should not be centered. Use existing `--fs-*` spacing, surface,
   text and divider tokens, not hardcoded light-theme colors.
2. **Header, feedback, content.** Use one `h1`, optional short context
   below it, and the primary action on the right, wrapping under the
   title on small screens. Put feedback next to the affected action.
   Keep the main table visible rather than making users navigate a hub
   for basic create, edit and delete. Use the same drawer for create and
   edit when both change the same set of fields; use a dialog for
   consequential confirmation.
3. **Reuse controls.** Use `app-button`: `primary` for the main action,
   `secondary` for alternatives, `quiet` for light row actions, and
   `danger` for destructive actions. An icon-only action needs a
   translated accessible label (and a tooltip where helpful).
   Use the same button variants on a native button via `button[appButton]`
   when keeping an existing native form or structural control. Reserve the
   `bare` variant for controls whose layout is part of their parent
   (for example a step indicator or a table disclosure).
   Use `appInput` on standard inputs and textareas and `app-checkbox` for
   checkbox fields; use `input[type=checkbox][appCheckbox]` when native
   constraint validation or native events are needed.
   Use `app-card`, `app-badge` and the date controls in the catalog. Use `app-select` for dropdowns that select a value; keep
   action menus separate. Give the input a label via `inputId` and
   `for`, or wrap the control in its label. Use its `native` variant
   only in a native modal dialog or when the form relies on browser
   validation. Show status in text, not color alone.
4. **Tables.** Use NG-ZORRO's `nz-table`, compact where there are many
   records. Zebra striping is on by default for NG-ZORRO and plain HTML tables.
   If a table specifically needs no stripes, import `DisableStripedRows` and
   set `[disableStripedRows]="true"` on the table. Use semantic column/row headers, consistent row hover and
   keyboard-accessible actions. Keep any horizontal scroll inside the
   table region, not across the whole page. Use pagination when the
   dataset warrants it, not to hide an otherwise manageable catalog.

For a staff table with a drawer, see
[Arrangørområder](../frontend/src/app/features/user-management/organizer-areas/organizer-areas.html).
It's a concrete example, not a component to copy and fork.

## Component inputs

In feature templates, name inputs for what they do: `data`, `loading`,
`size`, `showPagination`, `frontPagination`, `noResult`, and so on. Use
Fastasys' shared controls and adapters rather than wiring prefixed vendor
inputs at each call site. Component selectors and marker directives are not
inputs and still identify the control. For tables, use `nz-table appTable`
and `#table="fastasysTable"` to read `table.displayedRows` after pagination.

## Before asking for review

- Add Danish and English strings under [`frontend/public/assets/i18n`](../frontend/public/assets/i18n) and give the route the right sidebar active state.
- Try loading, empty, success and error states, keyboard navigation,
  long Danish labels, a narrow viewport and light/dark mode.
- Check access rules server-side, not just menu visibility. Confirm
  destructive actions name the affected item; preserve referenced records.
- Run frontend format, lint, test and build checks. For a meaningful
  visual change, show screenshots of the rendered Fastasys build with
  synthetic data, not just the design mock.
