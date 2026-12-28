using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Outlets.Persistence.Migrations
{
    public partial class AdoptExistingOutlets : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $outlets$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228142920_TransferOutletsOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Outlets.';
                    END IF;

                    PERFORM "Id", "Name", "NormalizedName", "Description", "IsActive" FROM "SalesOutlets" LIMIT 0;
                    PERFORM "OutletId", "UserId", "Role" FROM "SalesOutletMembers" LIMIT 0;
                    PERFORM "Id", "Name", "Description", "Price", "Stock", "Category", "IsActive", "OutletId", "Sku" FROM "Products" LIMIT 0;
                    PERFORM "Id", "ProductId", "ParticipantId", "Quantity", "TotalAmount", "SaleDate" FROM "Sales" LIMIT 0;
                END;
                $outlets$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original API migration history created the physical tables.
        }
    }
}
