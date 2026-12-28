using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Activities.Persistence.Migrations
{
    public partial class AdoptExistingActivityRunsSeats : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $activity$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228185617_TransferActivityRunSeatOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Activities.';
                    END IF;
                    PERFORM "Id", "ScheduleId", "Number", "RoomId" FROM "runs" LIMIT 0;
                    PERFORM "RunId", "SeatNumber", "Role", "ParticipantId" FROM "run_seats" LIMIT 0;
                END;
                $activity$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
