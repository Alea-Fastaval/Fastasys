using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    public partial class AddTemporaryUserPassword : TransferOrganizerAreasOwnership
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.AddColumn<DateTime>(
                name: "TemporaryPasswordExpiresAt", table: "users", type: "timestamp with time zone", nullable: true);

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Older application versions do not enforce first-login password changes.
            // Revoke pending temporary credentials before restoring that schema.
            migrationBuilder.Sql("""
                UPDATE users
                SET "PasswordHash" = '', "IsActive" = FALSE
                WHERE "TemporaryPasswordExpiresAt" IS NOT NULL;
                """);
            migrationBuilder.DropColumn(name: "TemporaryPasswordExpiresAt", table: "users");
        }
    }
}
