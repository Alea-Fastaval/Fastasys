using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.ApiService.Data.Migrations;

[DbContext(typeof(FastasysDbContext))]
[Migration("20261216214800_AddActivitySettingsPrivilege")]
public sealed class AddActivitySettingsPrivilege : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO privileges ("Name", "Key")
            SELECT 'Edit Activity Settings', 'activity_settings_edit'
            WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = 'activity_settings_edit');
            """
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Keep the catalog entry and any role assignments administrators made after deployment.
    }
}
