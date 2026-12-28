using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Tickets.Persistence.Migrations
{
    public partial class AdoptExistingTicketCatalog : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $tickets$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228172200_TransferTicketCatalogOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Tickets.';
                    END IF;

                    PERFORM "Id", "NameDa", "NameEn", "IsArchived" FROM ticket_categories LIMIT 0;
                    PERFORM "Id", "Name", "Price", "Day", "Kind", "TicketCategoryId", "IsAllConvention", "AgeGroup", "IsForAleaMembers", "IsForOrganizers", "IsFastaFamily", "IsOfferedInSignup" FROM ticket_types LIMIT 0;
                END;
                $tickets$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Legacy history created the existing tables; undo only the module marker.
        }
    }
}
