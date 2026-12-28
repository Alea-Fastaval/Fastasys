using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Boardgames.Persistence.Migrations
{
    public partial class AdoptExistingBoardgames : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $boardgames$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228135022_TransferBoardgamesOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Boardgames.';
                    END IF;

                    PERFORM "Id", "Author", "Barcode", "IsPresent", "MaxPlayers", "MinPlayers",
                            "PlayingTimeMinutes", "Publisher", "Title" FROM "Boardgames" LIMIT 0;
                    PERFORM "Id", "BoardgameId", "ParticipantId", "LoanedAt", "ReturnedAt" FROM "BoardgameLoans" LIMIT 0;
                    PERFORM "Id", "AvailableQuantity", "Description", "Name", "TotalQuantity" FROM "LoanItems" LIMIT 0;
                END;
                $boardgames$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original API migration history created the physical tables.
        }
    }
}
