using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.HeroForce.Persistence.Migrations
{
    public partial class AdoptExistingHeroAvailability : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $hero$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228180445_TransferHeroAvailabilityOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Hero Force.';
                    END IF;
                    PERFORM "Id", "NameDanish", "NameEnglish" FROM "hero_force_categories" LIMIT 0;
                    PERFORM "Id", "ParticipantId", "Date", "Period", "CategoryId" FROM "participant_hero_availability" LIMIT 0;
                END;
                $hero$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
