using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.HeroForce.Persistence.Migrations
{
    public partial class AdoptExistingHeroShifts : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $hero$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228181252_TransferHeroShiftOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Hero Force.';
                    END IF;
                    PERFORM "Id", "Name", "Description", "ColorHex", "AvailabilityCategoryId" FROM "HeroForceCategories" LIMIT 0;
                    PERFORM "Id", "OrganizerAreaId", "Title", "Description", "MeetingPlace", "StartTime", "EndTime", "RequestedParticipants", "Revision" FROM "HeroStaffingRequests" LIMIT 0;
                    PERFORM "Id", "CategoryId", "StaffingRequestId", "UsesTaskStart", "MeetingPlace", "Title", "Description", "StartTime", "EndTime", "MaxParticipants" FROM "HeroForceShifts" LIMIT 0;
                    PERFORM "ShiftId", "ParticipantId", "Id", "SignedUpAt" FROM "HeroForceShiftParticipants" LIMIT 0;
                END;
                $hero$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
