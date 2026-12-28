using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Lodging.Persistence.Migrations
{
    public partial class AdoptExistingLodging : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $lodging$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228174647_TransferLodgingOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Lodging.';
                    END IF;
                    PERFORM "ParticipantId", "Date", "RoomId" FROM "lodging_assignments" LIMIT 0;
                    PERFORM "Id", "EditionStart" FROM "lodging_groups" LIMIT 0;
                    PERFORM "ParticipantId", "EditionStart", "GroupId" FROM "lodging_group_members" LIMIT 0;
                END;
                $lodging$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
