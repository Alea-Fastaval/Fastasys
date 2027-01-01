using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.ApiService.Data.Migrations;

[DbContext(typeof(FastasysDbContext))]
[Migration("20270101114000_AddJuniorWaitlistPrivilege")]
public sealed class AddJuniorWaitlistPrivilege : TransferSignupSubmissionOwnership
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO privileges ("Name", "Key")
            SELECT 'Manage Junior waiting list', 'junior_waitlist_manage'
            WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = 'junior_waitlist_manage');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Retain grants which staff may already have assigned on rollback.
    }
}
