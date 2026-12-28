using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Activities.Persistence.Migrations
{
    public partial class AdoptExistingActivityWishes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $activity$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228184340_TransferActivityWishOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Activities.';
                    END IF;
                    PERFORM "ParticipantId", "ScheduleId", "Role", "Priority" FROM "schedule_signups" LIMIT 0;
                END;
                $activity$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
