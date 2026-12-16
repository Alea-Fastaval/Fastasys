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
   Use `app-input` for text, number, date and time fields, and set `multiline`
   for longer text. Pass the visible label as `label` (for example
   `<app-input label="Navn" />`); the component associates it with the native
   field automatically. Use `inputId` only if you need an explicit native field ID,
   such as for an external `<label for="…">`. For an intentionally visually
   unlabeled field, supply `ariaLabel` instead. Use `app-checkbox` for checkbox fields; use `input[type=checkbox][appCheckbox]` when native
   constraint validation or native events are needed.
   Use `app-card`, `app-badge` and the date controls in the catalog. Use `app-select` for dropdowns that select a value; keep
   action menus separate. Give the select a label via `inputId` and
   `for`, or wrap the control in its label. Use its `native` variant
   only in a native modal dialog or when the form relies on browser
   validation. Show status in text, not color alone.
   Use the shared `Notifications` service for the result of an action (including
   actions that navigate to another page), or `app-notification` to show a
   message already bound in a template. Do not add a page-specific flash service
   or an inline banner for an operation result. Notifications use NG ZORRO's
   default duration (4.5 seconds); `duration` is in milliseconds, and `persist`
   keeps the notice open until dismissed. Keep field errors, empty states,
   blocking page errors with retry, and information that must remain available
   (such as a newly generated password or Undo) in context.
4. **Tables.** Use the shared `app-table`, compact where there are many
   records. Supply header rows through `<ng-template #tableHead>` and one
   `<ng-template #tableBody>` per semantic row group. Use
   `#table="fastasysTable"` and `table.displayedRows` for paginated data.
   Zebra stripes are on by default. Set `[disableStripedRows]="true"`
   only when needed; plain HTML tables use the `DisableStripedRows`
   directive for that opt-out. Keep horizontal scrolling inside the table
   region, with semantic headers and keyboard-accessible actions.

For a staff table with a drawer, see
[Arrangørområder](../frontend/src/app/features/user-management/organizer-areas/organizer-areas.html).
It's a concrete example, not a component to copy and fork.

## Component inputs

Features and the app shell consume UI from `@shared/components`. Do not
import NG ZORRO controls or use its tags or template directives in a feature.
Add or extend a shared component when one is missing. Keep NG ZORRO bindings
inside the shared implementation and global setup inside `app.config.ts`.

Name public inputs for what they do: `data`, `loading`, `size`,
`showPagination`, `frontPagination`, `noResult`, and so on. Component
selectors and marker directives identify the control but are not inputs.

Use `<app-icon type="dashboard" />` for a literal icon name, and
`<app-icon [type]="item.icon" />` for a value from a template expression.
Use `ariaLabel` only if a standalone icon conveys information not already named
by its surrounding control or text. It names the image for screen readers
without adding visible text or a tooltip. Label an icon-only button on
`app-button`, not on its glyph. The icon registry selects glyph variants;
`app-icon` does not expose a per-use theme.

Angular 22 supplies OnPush by default. Omit the redundant setting; keep any
intentional `Eager` opt-in. Declare shared and feature inputs with `input()`
or `input.required()` and read them as signals. Use `output()` for events.
Use signal queries such as `viewChild()` and `contentChildren()` for component
or template references. Mark signal properties `readonly` so their reference
stays stable; writable signal values still change through `.set()` and `.update()`.
Do not read a required view or content query before the matching view or
content has rendered. Forwarded library inputs declared in `hostDirectives`
keep their mappings.
Use built-in template control flow (`@if`, `@for`, `@switch`) and `inject()` for
Angular dependencies. Ordinary constructors that initialize state or take
non-injected arguments do not need to be removed. ESLint enforces both Angular
conventions.

Run tests through `ng test` so Angular compiles these bindings before Vitest
runs them.

## Before asking for review

- Add Danish and English strings under [`frontend/public/assets/i18n`](../frontend/public/assets/i18n) and give the route the right sidebar active state.
- Try loading, empty, success and error states, keyboard navigation,
  long Danish labels, a narrow viewport and light/dark mode.
- Check access rules server-side, not just menu visibility. Confirm
  destructive actions name the affected item; preserve referenced records.
- When changing a component or swapping a control for a shared one, check its
  consumers for stale inputs and outputs. Angular accepts native host bindings
  such as `title` even if they are not component inputs. Keep intentional DOM
  attributes and companion-directive bindings; remove accidental leftovers.
- Run frontend format, lint, test and build checks. For a meaningful
  visual change, show screenshots of the rendered Fastasys build with
  synthetic data, not just the design mock.

### Sortable and filterable tables

Use the shared `app-table` `columns` input for this variant. Pass the table an array
of `TableColumn<Row>` descriptions in the same order as the cells rendered in
`#tableBody`. Each description has a stable `key`, a translated `title`, and
optional `align`, `sort`, and `filter`. The table creates the heading instead of
using the optional `#tableHead` template. Leave `columns` unset for existing tables
that need fully custom headings.

- A `sort` comparator compares two rows in ascending order. The shared table cycles
  through ascending, descending and no sort. Without `multipleSort` only one column
  can be active. With it, selecting the first heading sets first priority;
  selecting another sets the next priority. The numbers next to active headings
  show that order. Clear and reselect a column to move it to the end of the sort.
- A `filter` supplies its `options` (translated label and stable primitive value)
  and a `matches(row, value)` predicate. Options in one column match any selected
  value, while filters in different columns all apply. Set `multiple: false` for
  radio-button selection.
- Render `table.displayedRows` from the template reference
  `#table="fastasysTable"` so sorting and filtering run before client-side pagination,
  or on the complete supplied list when pagination is hidden. These controls
  process the supplied rows and do not implement a server-side query. The **Tables**
  section of the Component Catalog has a working example.
