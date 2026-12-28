using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    public partial class TransferFinanceOwnership : TransferOrganizerAreasOwnership
    {
        // Finance adopts the five existing budget and receipt tables without physical DDL.
        protected override void Up(MigrationBuilder migrationBuilder) { }
        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
