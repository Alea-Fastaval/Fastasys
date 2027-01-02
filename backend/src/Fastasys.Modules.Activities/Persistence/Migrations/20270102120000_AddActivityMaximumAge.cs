using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Modules.Activities.Persistence.Migrations;

public partial class AddActivityMaximumAge : AddJuniorSignupGroups
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<int>(name: "MaxAge", table: "activities", type: "integer", nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "MaxAge", table: "activities");
}
