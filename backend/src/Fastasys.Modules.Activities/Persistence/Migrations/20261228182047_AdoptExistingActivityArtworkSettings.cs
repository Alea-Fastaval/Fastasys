using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Activities.Persistence.Migrations
{
    public partial class AdoptExistingActivityArtworkSettings : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $activity$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228182045_TransferActivityArtworkSettingsOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Activities.';
                    END IF;
                    PERFORM "ActivityId", "AltText", "IsPublic", "Version", "ContentType", "Width", "Height", "Bytes" FROM "activity_artwork" LIMIT 0;
                    PERFORM "Id", "SmallKarma", "MediumKarma", "BigKarma" FROM "activity_settings" LIMIT 0;
                END;
                $activity$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
