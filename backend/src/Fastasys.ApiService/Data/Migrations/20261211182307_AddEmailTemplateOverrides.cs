using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEmailTemplateOverrides : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO privileges ("Name", "Key")
                SELECT 'Edit Email Templates', 'email_template_edit'
                WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = 'email_template_edit')
                """
            );

            migrationBuilder.CreateTable(
                name: "email_template_overrides",
                columns: table => new
                {
                    Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_email_template_overrides", x => new { x.Key, x.Language });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Non-admin roles may have been assigned this new privilege after the upgrade.
            migrationBuilder.Sql(
                """
                DELETE FROM role_privileges
                WHERE "PrivilegeId" IN (SELECT "Id" FROM privileges WHERE "Key" = 'email_template_edit');
                DELETE FROM privileges WHERE "Key" = 'email_template_edit';
                """
            );

            migrationBuilder.DropTable(
                name: "email_template_overrides");
        }
    }
}
