using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddScopedOrganizerBudgetAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsOrganizer",
                table: "organizer_area_assignments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Do not change any existing role or assign a role to anyone automatically.
            migrationBuilder.Sql(
                """
                INSERT INTO privileges ("Name", "Key")
                SELECT v.name, v.key FROM (VALUES
                    ('View budget proposals for assigned areas', 'budget_area_view'),
                    ('Edit proposals for assigned areas', 'budget_area_edit'),
                    ('Approve festival budgets', 'budget_approve'),
                    ('View Budget and Accounting', 'accounting_view')
                ) AS v(name, key)
                WHERE NOT EXISTS (SELECT 1 FROM privileges p WHERE p."Key" = v.key);

                WITH templates(name, description, permissions) AS (VALUES
                    ('FastaQuest Arrangør', 'Read budget proposals for areas where the user is assigned as an organizer.', ARRAY['budget_area_view']),
                    ('FastaQuest Områdeansvarlig', 'Read and edit budget proposals for assigned areas, and submit them for approval.', ARRAY['budget_area_view', 'budget_area_edit']),
                    ('HAG', 'Review and approve all area budgets and view the finance overview. Does not grant Alea payment or receipt permissions.', ARRAY['budget_approve', 'accounting_view'])
                ), created AS (
                    INSERT INTO roles ("Name", "Description")
                    SELECT t.name, t.description FROM templates t
                    WHERE NOT EXISTS (SELECT 1 FROM roles r WHERE lower(r."Name") = lower(t.name))
                    RETURNING "Id", "Name"
                )
                INSERT INTO role_privileges ("RoleId", "PrivilegeId")
                SELECT c."Id", p.id
                FROM created c JOIN templates t ON t.name = c."Name"
                CROSS JOIN LATERAL (
                    SELECT min("Id") AS id FROM privileges
                    WHERE "Key" = ANY(t.permissions) GROUP BY "Key"
                ) p;
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Keep manually assigned roles and do not silently convert organizers into area leads on rollback.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM organizer_area_assignments WHERE "IsOrganizer") THEN
                        RAISE EXCEPTION 'Cannot remove organizer access while organizer memberships exist';
                    END IF;
                END;
                $$;
                """
            );
            migrationBuilder.DropColumn(
                name: "IsOrganizer",
                table: "organizer_area_assignments");
        }
    }
}
