using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Modules.Activities.Persistence.Migrations;

public partial class AddSignupOnlySchedule : AddAutomaticJuniorSignupGrouping
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(name: "SignupOnly", table: "schedule_visibility", type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.AddCheckConstraint(name: "CK_schedule_visibility_signup_only", table: "schedule_visibility",
            sql: "NOT \"SignupOnly\" OR (\"ShowInSignup\" AND NOT \"ShowInProgramme\")");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_schedule_visibility_signup_only", table: "schedule_visibility");
        migrationBuilder.DropColumn(name: "SignupOnly", table: "schedule_visibility");
    }
}
