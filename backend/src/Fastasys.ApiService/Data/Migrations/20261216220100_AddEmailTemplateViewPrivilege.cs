using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.ApiService.Data.Migrations;

[DbContext(typeof(FastasysDbContext))]
[Migration("20261216220100_AddEmailTemplateViewPrivilege")]
public sealed class AddEmailTemplateViewPrivilege : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO privileges ("Name", "Key")
            SELECT 'View Email Templates', 'email_template_view'
            WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = 'email_template_view');
            """
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Preserve the catalog entry and its role assignments on rollback.
    }
}
