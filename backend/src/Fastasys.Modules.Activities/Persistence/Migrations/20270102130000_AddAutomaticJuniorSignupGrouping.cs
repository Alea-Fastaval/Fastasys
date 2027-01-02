using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Modules.Activities.Persistence.Migrations;

public partial class AddAutomaticJuniorSignupGrouping : AddActivityMaximumAge
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<bool>(name: "JuniorSharedSignupPerDay", table: "activities", type: "boolean", nullable: false, defaultValue: false);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "JuniorSharedSignupPerDay", table: "activities");
}
