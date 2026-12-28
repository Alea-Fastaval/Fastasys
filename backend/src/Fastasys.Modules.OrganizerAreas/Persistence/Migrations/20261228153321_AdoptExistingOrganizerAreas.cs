using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.OrganizerAreas.Persistence.Migrations
{
    public partial class AdoptExistingOrganizerAreas : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $areas$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228153318_TransferOrganizerAreasOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before OrganizerAreas.';
                    END IF;

                    PERFORM "Id", "NameDanish", "NameEnglish", "Subcategory", "AreaEmail", "IsArchived" FROM organizer_areas LIMIT 0;
                    PERFORM "AreaId", "Year", "Notes", "BudgetSubmitted" FROM organizer_area_years LIMIT 0;
                    PERFORM "Id", "AreaId", "Year", "IsHagContact", "IsOrganizer", "UserId", "Name" FROM organizer_area_assignments LIMIT 0;
                END;
                $areas$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original API migration history created the physical tables.
        }
    }
}
