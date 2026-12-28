using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    public partial class TransferAnnualCalendarOwnership : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The AnnualCalendar context adopts the same table. Only this model's ownership changes.
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Returning ownership to the old model does not recreate or drop the existing table.
        }
    }
}
