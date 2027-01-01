using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.ApiService.Data.Migrations;

[Migration("20270101230001_AddProgrammePublicationPrivilege")]
public sealed class AddProgrammePublicationPrivilege : TransferSignupSubmissionOwnership
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        INSERT INTO privileges ("Name", "Key")
        SELECT 'Publish activity programme', 'programme_publish'
        WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = 'programme_publish');
        """);

    // Retain grants which administrators may already have assigned on rollback.
    protected override void Down(MigrationBuilder migrationBuilder) { }
}
