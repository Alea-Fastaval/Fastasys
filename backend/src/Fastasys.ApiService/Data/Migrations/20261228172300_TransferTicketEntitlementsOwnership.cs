using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    public partial class TransferTicketEntitlementsOwnership : TransferTicketCatalogOwnership
    {
        // Transfer entitlement ownership; the actual participant cascade and ticket restriction remain unchanged.
        protected override void Up(MigrationBuilder migrationBuilder) { }
        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
