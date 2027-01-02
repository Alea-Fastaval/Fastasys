using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Modules.Activities.Persistence.Migrations;

public partial class AddProgrammePublication : AdoptExistingActivityRunsSeats
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "programme_publications",
            columns: table => new
            {
                ActivityId = table.Column<int>(type: "integer", nullable: false),
                FestivalYear = table.Column<int>(type: "integer", nullable: false),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_programme_publications", row => new { row.ActivityId, row.FestivalYear });
                table.ForeignKey("FK_programme_publications_activities_ActivityId", row => row.ActivityId,
                    "activities", "Id", onDelete: ReferentialAction.Cascade);
            });
        migrationBuilder.CreateIndex("IX_programme_publications_FestivalYear", "programme_publications", "FestivalYear");
        migrationBuilder.CreateTable(
            name: "schedule_visibility",
            columns: table => new
            {
                ScheduleId = table.Column<int>(type: "integer", nullable: false),
                ShowInSignup = table.Column<bool>(type: "boolean", nullable: false),
                ShowInProgramme = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_schedule_visibility", row => row.ScheduleId);
                table.ForeignKey("FK_schedule_visibility_schedule_ScheduleId", row => row.ScheduleId,
                    "schedule", "Id", onDelete: ReferentialAction.Cascade);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("schedule_visibility");
        migrationBuilder.DropTable("programme_publications");
    }
}
