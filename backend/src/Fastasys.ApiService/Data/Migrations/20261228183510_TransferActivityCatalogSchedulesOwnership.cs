using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    public partial class TransferActivityCatalogSchedulesOwnership : TransferActivityArtworkSettingsOwnership
    {
        // Activities adopts existing catalog and schedule tables without DDL.
        protected override void Up(MigrationBuilder migrationBuilder) { }
        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
