using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Tickets.Persistence.Migrations
{
    public partial class AdoptExistingTicketEntitlements : AdoptExistingTicketCatalog
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $entitlements$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228172300_TransferTicketEntitlementsOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy ticket entitlement ownership marker before Tickets.';
                    END IF;
                    PERFORM "ParticipantId", "TicketTypeId" FROM participant_tickets LIMIT 0;
                END;
                $entitlements$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
