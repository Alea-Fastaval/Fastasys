using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Signup.Persistence.Migrations;

public partial class AddSignupReviewContext : AddSignupConfirmationDispatch
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(
            name: "ReviewedContext",
            table: "signup_submissions",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "ReviewedContext", table: "signup_submissions");
}
