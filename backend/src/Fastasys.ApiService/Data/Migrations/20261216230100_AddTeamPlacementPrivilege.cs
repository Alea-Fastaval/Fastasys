using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.ApiService.Data.Migrations;

[DbContext(typeof(FastasysDbContext))]
[Migration("20261216230100_AddTeamPlacementPrivilege")]
public sealed class AddTeamPlacementPrivilege : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO privileges ("Name", "Key")
            SELECT 'Team Scheduler', 'team_assignment_edit'
            WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = 'team_assignment_edit');
            """
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Preserve the catalog entry and its role assignments on rollback.
    }
}
