using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

namespace Fastasys.Modules.Activities.Persistence.Migrations;

public partial class AddJuniorSignupGroups : AddProgrammePublication
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "junior_signup_groups",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                ActivityId = table.Column<int>(type: "integer", nullable: false),
                ConventionDay = table.Column<DateOnly>(type: "date", nullable: false),
                MaxPlayerWishes = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_junior_signup_groups", row => row.Id);
                table.CheckConstraint("CK_junior_signup_groups_max_player_wishes", "\"MaxPlayerWishes\" >= 0");
                table.ForeignKey("FK_junior_signup_groups_activities_ActivityId", row => row.ActivityId,
                    "activities", "Id", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_junior_signup_groups_ActivityId_ConventionDay", "junior_signup_groups",
            new[] { "ActivityId", "ConventionDay" }, unique: true);

        migrationBuilder.CreateTable(
            name: "junior_signup_group_members",
            columns: table => new
            {
                ScheduleId = table.Column<int>(type: "integer", nullable: false),
                GroupId = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_junior_signup_group_members", row => row.ScheduleId);
                table.ForeignKey("FK_junior_signup_group_members_schedule_ScheduleId", row => row.ScheduleId,
                    "schedule", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_junior_signup_group_members_junior_signup_groups_GroupId", row => row.GroupId,
                    "junior_signup_groups", "Id", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_junior_signup_group_members_GroupId", "junior_signup_group_members", "GroupId");

        migrationBuilder.CreateTable(
            name: "junior_signup_group_wishes",
            columns: table => new
            {
                ParticipantId = table.Column<int>(type: "integer", nullable: false),
                GroupId = table.Column<int>(type: "integer", nullable: false),
                Role = table.Column<string>(type: "text", nullable: false),
                Priority = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_junior_signup_group_wishes", row => new { row.ParticipantId, row.GroupId, row.Role });
                table.ForeignKey("FK_junior_signup_group_wishes_participants_ParticipantId", row => row.ParticipantId,
                    "participants", "Id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_junior_signup_group_wishes_junior_signup_groups_GroupId", row => row.GroupId,
                    "junior_signup_groups", "Id", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_junior_signup_group_wishes_GroupId", "junior_signup_group_wishes", "GroupId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("junior_signup_group_wishes");
        migrationBuilder.DropTable("junior_signup_group_members");
        migrationBuilder.DropTable("junior_signup_groups");
    }
}
