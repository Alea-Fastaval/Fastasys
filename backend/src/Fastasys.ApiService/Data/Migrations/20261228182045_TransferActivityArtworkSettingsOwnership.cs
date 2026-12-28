using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    public partial class TransferActivityArtworkSettingsOwnership : TransferHeroShiftOwnership
    {
        // Activities adopts existing artwork and karma settings tables without DDL.
        protected override void Up(MigrationBuilder migrationBuilder) { }
        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
