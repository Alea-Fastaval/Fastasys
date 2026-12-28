using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    public partial class TransferBoardgamesOwnership : TransferAnnualCalendarOwnership
    {
        // Only model ownership changes; the module adopts the existing tables and constraints.
        protected override void Up(MigrationBuilder migrationBuilder) { }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
