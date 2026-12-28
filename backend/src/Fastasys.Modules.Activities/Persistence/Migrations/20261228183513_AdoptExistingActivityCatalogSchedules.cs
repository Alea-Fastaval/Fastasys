using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Activities.Persistence.Migrations
{
    public partial class AdoptExistingActivityCatalogSchedules : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $activity$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228183510_TransferActivityCatalogSchedulesOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Activities.';
                    END IF;
                    PERFORM "Id", "Title", "Type", "KarmaType", "UpdatedAt" FROM "activities" LIMIT 0;
                    PERFORM "Id", "ActivityId", "StartTime", "EndTime", "RoomId", "CancelledAt", "BriefingStartTime", "BriefingRoomId" FROM "schedule" LIMIT 0;
                    PERFORM "Id", "ScheduleId", "StartTime", "EndTime", "RoomId" FROM "schedule_blocks" LIMIT 0;
                END;
                $activity$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
