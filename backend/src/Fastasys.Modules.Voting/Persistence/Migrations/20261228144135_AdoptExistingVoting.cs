using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Voting.Persistence.Migrations
{
    public partial class AdoptExistingVoting : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $voting$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228144132_TransferVotingOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Voting.';
                    END IF;

                    PERFORM "CodeHash", "ScheduleId", "ExpiresAt", "CastAt", "Choice" FROM scenario_ballots LIMIT 0;
                END;
                $voting$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original API migration history created the physical table.
        }
    }
}
